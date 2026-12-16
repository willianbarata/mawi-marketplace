using System.Security.Cryptography;
using Mawi.Market.Application.Abstractions;
using Mawi.Market.Application.Events;
using Mawi.Market.Application.Messaging;
using Mawi.Market.Modules.Catalog.Contracts;
using Mawi.Market.Modules.Geo.Contracts;
using Mawi.Market.Modules.Identity.Contracts;
using Mawi.Market.Modules.Ordering.Contracts;
using Mawi.Market.Modules.Ordering.Domain;
using Mawi.Market.Modules.Payments.Contracts;
using Mawi.Market.Modules.Sellers.Contracts;
using Mawi.Market.SharedKernel.Domain;
using Mawi.Market.SharedKernel.Results;
using Mawi.Market.SharedKernel.Time;
using Microsoft.Extensions.Logging;

namespace Mawi.Market.Modules.Ordering.Application;

// ---------- DTOs do carrinho multi-loja e pedido-pai (SPEC-MKT-001) ----------

public sealed record MarketCartLineDto(
    Guid Id,
    Guid SellerId,
    Guid ProductId,
    Guid VariantId,
    string Name,
    string? VariantName,
    int Quantity,
    string? Notes,
    long? UnitPriceCents,
    long? TotalCents,
    string? Problem);

public sealed record MarketCartGroupDto(
    Guid SellerId,
    string? SellerName,
    string? SellerSlug,
    string? StoreState,
    string FulfillmentMode,
    IReadOnlyList<MarketCartLineDto> Lines,
    long SubtotalCents,
    int ItemCount);

public sealed record MarketCartDto(
    IReadOnlyList<MarketCartGroupDto> Groups,
    long SubtotalCents,
    int ItemCount,
    int StoreCount);

public sealed record MarketCheckoutGroupQuoteDto(
    Guid SellerId,
    string SellerName,
    string SellerSlug,
    string FulfillmentMode,
    long SubtotalCents,
    long DeliveryFeeCents,
    long DiscountCents,
    long TotalCents,
    int EtaMinutes,
    long MinimumOrderCents,
    bool RequiresCode,
    string? Problem);

public sealed record MarketCheckoutQuoteDto(
    IReadOnlyList<MarketCheckoutGroupQuoteDto> Groups,
    long SubtotalCents,
    long DeliveryFeeCents,
    long DiscountCents,
    long TotalCents,
    IReadOnlyList<string> PaymentMethods,
    bool RequiresAddress,
    bool CanPlace);

public sealed record PlacedCheckoutOrderDto(
    Guid OrderId,
    Guid SellerId,
    string SellerName,
    int Number,
    string Status,
    string FulfillmentMode,
    long SubtotalCents,
    long DeliveryFeeCents,
    long TotalCents);

public sealed record PlacedCheckoutDto(
    Guid CheckoutId,
    string PaymentMethod,
    long SubtotalCents,
    long DeliveryFeeCents,
    long DiscountCents,
    long TotalCents,
    IReadOnlyList<PlacedCheckoutOrderDto> Orders);

public sealed record CheckoutDetailDto(
    Guid CheckoutId,
    string PaymentMethod,
    long SubtotalCents,
    long DeliveryFeeCents,
    long DiscountCents,
    long TotalCents,
    DateTimeOffset CreatedAt,
    IReadOnlyList<OrderDto> Orders);

// ---------- Visão do carrinho multi-loja ----------

internal sealed class MarketCartView(IMenuPricing pricing, ISellerDirectory sellers, IStoreAvailability availability)
{
    public async Task<MarketCartDto> BuildAsync(MarketCart? cart, CancellationToken cancellationToken)
    {
        if (cart is null || cart.Lines.Count == 0)
        {
            return new MarketCartDto([], 0, 0, 0);
        }

        var groups = new List<MarketCartGroupDto>();
        foreach (var bySeller in cart.Lines.GroupBy(l => l.SellerId))
        {
            var sellerId = bySeller.Key;
            var seller = await sellers.FindVisibleAsync(sellerId, cancellationToken);
            var status = await availability.GetStatusAsync(sellerId, cancellationToken);
            var lines = new List<MarketCartLineDto>();
            foreach (var line in bySeller)
            {
                var priced = await pricing.PriceAsync([new PriceLineRequest(line.ProductId, null, [], null, line.VariantId, line.Quantity)], status.IsOpen, cancellationToken);
                var p = priced.IsSuccess ? priced.Value[0] : null;
                lines.Add(new MarketCartLineDto(
                    line.Id,
                    sellerId,
                    line.ProductId,
                    line.VariantId,
                    p?.Name ?? line.Name,
                    p?.SizeName ?? line.VariantName,
                    line.Quantity,
                    line.Notes,
                    p?.UnitPriceCents,
                    p is null ? null : p.UnitPriceCents * line.Quantity,
                    priced.IsSuccess ? null : priced.Error.Message));
            }

            groups.Add(new MarketCartGroupDto(
                sellerId,
                seller?.TradeName,
                seller?.Slug,
                status.State,
                OrderMap.Fulfillment(cart.FulfillmentFor(sellerId)),
                lines,
                lines.Sum(l => l.TotalCents ?? 0),
                lines.Sum(l => l.Quantity)));
        }

        return new MarketCartDto(
            groups,
            groups.Sum(g => g.SubtotalCents),
            groups.Sum(g => g.ItemCount),
            groups.Count);
    }
}

// ---------- Comandos e consultas do carrinho multi-loja ----------

public sealed record GetMarketCartQuery : IQuery<MarketCartDto>;

internal sealed class GetMarketCartHandler(IOrderingStore store, ICurrentUser user, MarketCartView view)
    : IQueryHandler<GetMarketCartQuery, MarketCartDto>
{
    public async Task<Result<MarketCartDto>> Handle(GetMarketCartQuery request, CancellationToken cancellationToken) =>
        await view.BuildAsync(await store.GetMarketCartAsync(user.UserId!.Value, cancellationToken), cancellationToken);
}

public sealed record PutMarketCartLineCommand(Guid? LineId, Guid ProductId, Guid VariantId, int Quantity, string? Notes = null) : ICommand<MarketCartDto>;

internal sealed class PutMarketCartLineHandler(
    IOrderingStore store,
    ICurrentUser user,
    IMenuPricing pricing,
    ISellerDirectory sellers,
    MarketCartView view)
    : ICommandHandler<PutMarketCartLineCommand, MarketCartDto>
{
    public async Task<Result<MarketCartDto>> Handle(PutMarketCartLineCommand request, CancellationToken cancellationToken)
    {
        var customerId = user.UserId!.Value;
        var priced = await pricing.PriceAsync([new PriceLineRequest(request.ProductId, null, [], null, request.VariantId, request.Quantity)], storeOpen: true, cancellationToken);
        if (priced.IsFailure)
        {
            return priced.Error;
        }

        var item = priced.Value[0];
        if (item.VariantId is not { } variantId)
        {
            return Error.Validation("ordering.retail_product_required", "Use um produto de varejo com variação no carrinho de Lojas.");
        }

        if (await sellers.FindVisibleAsync(item.SellerId, cancellationToken) is null)
        {
            return OrderingErrors.StoreClosed;
        }

        var cart = await store.GetMarketCartAsync(customerId, cancellationToken);
        if (cart is null)
        {
            cart = MarketCart.For(customerId);
            store.Add(cart);
        }

        var put = cart.Put(new MarketCartLine(
            request.LineId ?? Guid.Empty,
            item.SellerId,
            request.ProductId,
            variantId,
            item.Name,
            item.SizeName,
            request.Quantity,
            request.Notes));
        if (put.IsFailure)
        {
            return put.Error;
        }

        await store.SaveChangesAsync(cancellationToken);
        return await view.BuildAsync(cart, cancellationToken);
    }
}

public sealed record RemoveMarketCartLineCommand(Guid LineId) : ICommand<MarketCartDto>;

internal sealed class RemoveMarketCartLineHandler(IOrderingStore store, ICurrentUser user, MarketCartView view)
    : ICommandHandler<RemoveMarketCartLineCommand, MarketCartDto>
{
    public async Task<Result<MarketCartDto>> Handle(RemoveMarketCartLineCommand request, CancellationToken cancellationToken)
    {
        var cart = await store.GetMarketCartAsync(user.UserId!.Value, cancellationToken);
        if (cart is null)
        {
            return OrderingErrors.CartLineNotFound;
        }

        var removed = cart.Remove(request.LineId);
        if (removed.IsFailure)
        {
            return removed.Error;
        }

        await store.SaveChangesAsync(cancellationToken);
        return await view.BuildAsync(cart, cancellationToken);
    }
}

public sealed record SetMarketCartFulfillmentCommand(Guid SellerId, string FulfillmentMode) : ICommand<MarketCartDto>;

internal sealed class SetMarketCartFulfillmentHandler(IOrderingStore store, ICurrentUser user, MarketCartView view)
    : ICommandHandler<SetMarketCartFulfillmentCommand, MarketCartDto>
{
    public async Task<Result<MarketCartDto>> Handle(SetMarketCartFulfillmentCommand request, CancellationToken cancellationToken)
    {
        var mode = OrderMap.ParseFulfillment(request.FulfillmentMode);
        if (mode is null)
        {
            return OrderingErrors.FulfillmentInvalid;
        }

        var cart = await store.GetMarketCartAsync(user.UserId!.Value, cancellationToken);
        if (cart is null || cart.Lines.All(l => l.SellerId != request.SellerId))
        {
            return OrderingErrors.CartEmpty;
        }

        cart.SetFulfillment(request.SellerId, mode.Value);
        await store.SaveChangesAsync(cancellationToken);
        return await view.BuildAsync(cart, cancellationToken);
    }
}

public sealed record ClearMarketCartCommand : ICommand;

internal sealed class ClearMarketCartHandler(IOrderingStore store, ICurrentUser user) : ICommandHandler<ClearMarketCartCommand>
{
    public async Task<Result> Handle(ClearMarketCartCommand request, CancellationToken cancellationToken)
    {
        if (await store.GetMarketCartAsync(user.UserId!.Value, cancellationToken) is { } cart)
        {
            cart.Clear();
            await store.SaveChangesAsync(cancellationToken);
        }

        return Result.Success();
    }
}

// ---------- Planejamento, cotação e fechamento multi-loja (RN-MKT1-02/03) ----------

internal sealed record PlannedStoreGroup(
    VisibleSellerRef Seller,
    FulfillmentMode FulfillmentMode,
    IReadOnlyList<OrderLine> Lines,
    long DeliveryFeeCents,
    int EtaMinutes,
    long DiscountCents,
    long MinimumOrderCents,
    bool RequiresCode,
    DeliveryAddress DeliveryAddress)
{
    public long SubtotalCents => Lines.Sum(l => l.TotalCents);

    public long TotalCents => Math.Max(0, SubtotalCents + DeliveryFeeCents - DiscountCents);
}

public sealed record QuoteMarketCheckoutQuery(Guid? AddressId) : IQuery<MarketCheckoutQuoteDto>;

internal sealed class QuoteMarketCheckoutHandler(
    IOrderingStore store,
    ICurrentUser user,
    IMenuPricing pricing,
    ISellerDirectory sellers,
    IStoreAvailability availability,
    ICustomerAddresses addresses,
    IDeliveryQuotes quotes,
    IOrderSettlement settlement,
    OrderingOptions options)
    : IQueryHandler<QuoteMarketCheckoutQuery, MarketCheckoutQuoteDto>
{
    public async Task<Result<MarketCheckoutQuoteDto>> Handle(QuoteMarketCheckoutQuery request, CancellationToken cancellationToken)
    {
        var customerId = user.UserId!.Value;
        var cart = await store.GetMarketCartAsync(customerId, cancellationToken);
        if (cart is null || cart.Lines.Count == 0)
        {
            return OrderingErrors.CartEmpty;
        }

        var requiresAddress = cart.Lines.Select(l => l.SellerId).Distinct().Any(sid => cart.FulfillmentFor(sid) == FulfillmentMode.Delivery);
        CustomerAddressRef? address = null;
        if (request.AddressId is { } addressId)
        {
            address = await addresses.GetAsync(customerId, addressId, cancellationToken);
            if (address is null)
            {
                return Error.NotFound("geo.address_not_found", "Endereço não encontrado.");
            }
        }

        var groupQuotes = new List<MarketCheckoutGroupQuoteDto>();
        var allAcceptOnline = true;
        foreach (var bySeller in cart.Lines.GroupBy(l => l.SellerId))
        {
            var sellerId = bySeller.Key;
            var mode = cart.FulfillmentFor(sellerId);
            var seller = await sellers.FindVisibleAsync(sellerId, cancellationToken);
            var settings = await store.GetSettingsOfAnyAsync(sellerId, cancellationToken) ?? StoreOrderSettings.Default(sellerId);
            var status = await availability.GetStatusAsync(sellerId, cancellationToken);
            var acceptsOnline = await settlement.AcceptsOnlineAsync(sellerId, cancellationToken);
            allAcceptOnline &= acceptsOnline;

            string? problem = null;
            if (seller is null || !status.IsOpen)
            {
                problem = OrderingErrors.StoreClosed.Message;
            }
            else if (!acceptsOnline)
            {
                problem = OrderingErrors.MarketPaymentOnlineOnly.Message;
            }

            var priced = await pricing.PriceAsync(
                bySeller.Select(l => new PriceLineRequest(l.ProductId, null, [], null, l.VariantId, l.Quantity)).ToList(),
                storeOpen: true,
                cancellationToken);
            long subtotal = 0;
            bool hasAgeOrSwap = false;
            if (priced.IsFailure)
            {
                problem ??= priced.Error.Message;
            }
            else
            {
                subtotal = bySeller.Zip(priced.Value, (c, p) => p.UnitPriceCents * c.Quantity).Sum();
                hasAgeOrSwap = priced.Value.Any(p => p.MinimumAge is not null || p.Attributes.ContainsKey("troca"));
                if (subtotal < settings.MinimumOrderCents)
                {
                    problem ??= OrderingErrors.BelowMinimum.Message;
                }
            }

            long fee = 0;
            var eta = settings.DefaultPrepMinutes;
            if (mode == FulfillmentMode.Delivery)
            {
                if (address is null)
                {
                    problem ??= OrderingErrors.AddressRequired.Message;
                }
                else
                {
                    var quote = await quotes.QuoteAsync(sellerId, address.Latitude, address.Longitude, cancellationToken);
                    if (!quote.Delivers)
                    {
                        problem ??= "A loja não entrega nesse endereço.";
                    }
                    else
                    {
                        fee = quote.FeeCents ?? 0;
                        eta = quote.EtaMinutes ?? settings.DefaultPrepMinutes;
                    }
                }
            }

            var total = subtotal + fee;
            var requiresCode = mode == FulfillmentMode.Pickup || total >= options.DeliveryCodeFromCents || hasAgeOrSwap;
            groupQuotes.Add(new MarketCheckoutGroupQuoteDto(
                sellerId,
                seller?.TradeName ?? string.Empty,
                seller?.Slug ?? string.Empty,
                OrderMap.Fulfillment(mode),
                subtotal,
                fee,
                0,
                total,
                eta,
                settings.MinimumOrderCents,
                requiresCode,
                problem));
        }

        IReadOnlyList<string> methods = allAcceptOnline ? [PaymentMethodNames.Pix, PaymentMethodNames.Card] : [];
        return new MarketCheckoutQuoteDto(
            groupQuotes,
            groupQuotes.Sum(g => g.SubtotalCents),
            groupQuotes.Sum(g => g.DeliveryFeeCents),
            groupQuotes.Sum(g => g.DiscountCents),
            groupQuotes.Sum(g => g.TotalCents),
            methods,
            requiresAddress,
            allAcceptOnline && groupQuotes.All(g => g.Problem is null));
    }
}

public sealed record PlaceMarketCheckoutCommand(Guid? AddressId, string PaymentMethod, string? Notes = null) : ICommand<PlacedCheckoutDto>;

internal sealed class PlaceMarketCheckoutHandler(
    IOrderingStore store,
    IInventoryService inventory,
    ICurrentUser user,
    IMenuPricing pricing,
    ISellerDirectory sellers,
    IStoreAvailability availability,
    ICustomerAddresses addresses,
    IDeliveryQuotes quotes,
    IAccountDirectory accounts,
    IOrderSettlement settlement,
    ISellerContextSetter scope,
    IEventBus bus,
    OrderingOptions options,
    IClock clock,
    ILogger<PlaceMarketCheckoutHandler> logger)
    : ICommandHandler<PlaceMarketCheckoutCommand, PlacedCheckoutDto>
{
    public async Task<Result<PlacedCheckoutDto>> Handle(PlaceMarketCheckoutCommand request, CancellationToken cancellationToken)
    {
        if (request.Notes is { Length: > 300 })
        {
            return OrderingErrors.NotesTooLong;
        }

        var method = OrderMap.ParseMethod(request.PaymentMethod);
        if (method is not (PaymentMethod.Pix or PaymentMethod.Card))
        {
            return OrderingErrors.MarketPaymentOnlineOnly;
        }

        var customerId = user.UserId!.Value;
        var cart = await store.GetMarketCartAsync(customerId, cancellationToken);
        if (cart is null || cart.Lines.Count == 0)
        {
            return OrderingErrors.CartEmpty;
        }

        var requiresAddress = cart.Lines.Select(l => l.SellerId).Distinct().Any(sid => cart.FulfillmentFor(sid) == FulfillmentMode.Delivery);
        CustomerAddressRef? address = null;
        if (request.AddressId is { } addressId)
        {
            address = await addresses.GetAsync(customerId, addressId, cancellationToken);
            if (address is null)
            {
                return Error.NotFound("geo.address_not_found", "Endereço não encontrado.");
            }
        }
        else if (requiresAddress)
        {
            return OrderingErrors.AddressRequired;
        }

        var now = clock.UtcNow;
        var localDate = OrderMap.LocalDate(now);
        var plannedGroups = new List<PlannedStoreGroup>();
        int? maxMinAge = null;

        foreach (var bySeller in cart.Lines.GroupBy(l => l.SellerId).OrderBy(g => g.Key))
        {
            var sellerId = bySeller.Key;
            var mode = cart.FulfillmentFor(sellerId);
            var seller = await sellers.FindVisibleAsync(sellerId, cancellationToken);
            if (seller is null || !(await availability.GetStatusAsync(sellerId, cancellationToken)).IsOpen)
            {
                return OrderingErrors.StoreClosed;
            }

            if (!await settlement.AcceptsOnlineAsync(sellerId, cancellationToken))
            {
                return OrderingErrors.MarketPaymentOnlineOnly;
            }

            var priced = await pricing.PriceAsync(
                bySeller.Select(l => new PriceLineRequest(l.ProductId, null, [], null, l.VariantId, l.Quantity)).ToList(),
                storeOpen: true,
                cancellationToken);
            if (priced.IsFailure)
            {
                return priced.Error;
            }

            var lines = bySeller.Zip(priced.Value, (c, p) => new OrderLine(
                Guid.CreateVersion7(),
                c.ProductId,
                null,
                null,
                p.Name,
                p.SizeName,
                null,
                [],
                c.Quantity,
                p.UnitPriceCents,
                c.Notes,
                p.Attributes.ToDictionary(),
                p.MinimumAge,
                VariantId: p.VariantId)).ToList();

            var groupAge = lines.Max(l => l.MinimumAge);
            if (groupAge is { } age && (maxMinAge is null || age > maxMinAge))
            {
                maxMinAge = age;
            }

            var settings = await store.GetSettingsOfAnyAsync(sellerId, cancellationToken) ?? StoreOrderSettings.Default(sellerId);
            var subtotal = lines.Sum(l => l.TotalCents);
            if (subtotal < settings.MinimumOrderCents)
            {
                return OrderingErrors.BelowMinimum;
            }

            long fee = 0;
            var eta = settings.DefaultPrepMinutes;
            DeliveryAddress deliveryAddress;
            if (mode == FulfillmentMode.Delivery)
            {
                var quote = await quotes.QuoteAsync(sellerId, address!.Latitude, address.Longitude, cancellationToken);
                if (!quote.Delivers)
                {
                    return Error.Validation("geo.out_of_area", "A loja não entrega nesse endereço.");
                }

                fee = quote.FeeCents ?? 0;
                eta = quote.EtaMinutes ?? settings.DefaultPrepMinutes;
                deliveryAddress = new DeliveryAddress(address.Id, address.Text, address.Reference, address.Latitude, address.Longitude);
            }
            else
            {
                deliveryAddress = new DeliveryAddress(Guid.Empty, $"Retirada na loja: {seller.TradeName}", null, 0, 0);
            }

            var requiresCode = mode == FulfillmentMode.Pickup
                || subtotal + fee >= options.DeliveryCodeFromCents
                || lines.Any(l => l.MinimumAge is not null || l.Attributes.ContainsKey("troca"));

            plannedGroups.Add(new PlannedStoreGroup(seller, mode, lines, fee, eta, 0, settings.MinimumOrderCents, requiresCode, deliveryAddress));
        }

        if (maxMinAge is { } minAge)
        {
            var birth = await accounts.GetBirthDateAsync(customerId, cancellationToken);
            if (birth is null)
            {
                return OrderingErrors.AgeRequired;
            }

            if (birth.Value.AddYears(minAge) > localDate)
            {
                return OrderingErrors.Underage;
            }
        }

        var checkoutId = Ids.New();
        var summary = (await accounts.GetSummariesAsync([customerId], cancellationToken)).FirstOrDefault();
        var phone = await accounts.GetPhoneAsync(customerId, cancellationToken);
        var builtOrders = new List<(Order Order, List<StockReservationLine> StockLines)>(plannedGroups.Count);

        foreach (var group in plannedGroups)
        {
            var number = await store.NextNumberAsync(group.Seller.Id, localDate, cancellationToken);
            var commissionBps = await settlement.CommissionBpsAsync(group.Seller.Id, cancellationToken);
            var code = group.RequiresCode
                ? RandomNumberGenerator.GetInt32(0, 10_000).ToString("D4", System.Globalization.CultureInfo.InvariantCulture)
                : null;
            var order = Order.Place(
                new PlaceOrderData(
                    group.Seller.Id,
                    group.Seller.TradeName,
                    customerId,
                    summary?.Name,
                    phone,
                    number,
                    localDate,
                    group.Lines,
                    group.DeliveryFeeCents,
                    group.EtaMinutes,
                    group.DeliveryAddress,
                    method.Value,
                    request.Notes,
                    code,
                    commissionBps,
                    checkoutId,
                    group.FulfillmentMode),
                now,
                options.MarketAcceptMinutes);
            var stockLines = group.Lines
                .Where(l => l.VariantId is not null)
                .Select(l => new StockReservationLine(l.VariantId!.Value, l.Quantity))
                .ToList();
            builtOrders.Add((order, stockLines));
        }

        // Reserva estoque de todas as lojas antes de gravar; se qualquer loja falhar, libera todas as reservas feitas (CA-MKT1-04).
        var reservedOrderIds = new List<Guid>(builtOrders.Count);
        foreach (var (order, stockLines) in builtOrders)
        {
            if (stockLines.Count == 0)
            {
                continue;
            }

            var reserved = await inventory.ReserveAsync(order.Id, order.SellerId, stockLines, now.AddMinutes(options.UnpaidMinutes), cancellationToken);
            if (reserved.IsFailure)
            {
                foreach (var rollbackOrderId in reservedOrderIds)
                {
                    await inventory.ReleaseAsync(rollbackOrderId, CancellationToken.None);
                }

                return reserved.Error;
            }

            reservedOrderIds.Add(order.Id);
        }

        var checkout = Domain.Checkout.Create(
            checkoutId,
            customerId,
            builtOrders.Select(x => x.Order.Id).ToList(),
            method.Value,
            plannedGroups.Sum(g => g.SubtotalCents),
            plannedGroups.Sum(g => g.DeliveryFeeCents),
            plannedGroups.Sum(g => g.DiscountCents),
            now);

        try
        {
            // Grava pedido-pai e limpa carrinho multi-loja.
            store.Add(checkout);
            cart.Clear();
            await store.SaveChangesAsync(cancellationToken);

            // Grava cada subpedido no escopo da respectiva loja (IOwnedBySeller).
            foreach (var (order, _) in builtOrders)
            {
                scope.SetSeller(order.SellerId);
                store.Add(order);
                bus.Publish(new OrderPlacedIntegrationEvent(order.Id, order.SellerId, customerId, order.Number, order.TotalCents, OrderMap.Method(method.Value)));
                await store.SaveChangesAsync(cancellationToken);
            }

            scope.Clear();
        }
        catch
        {
            scope.Clear();
            foreach (var rollbackOrderId in reservedOrderIds)
            {
                await inventory.ReleaseAsync(rollbackOrderId, CancellationToken.None);
            }

            throw;
        }

        logger.LogInformation("Checkout multi-loja criado: {CheckoutId}, {StoreCount} lojas, total {TotalCents} centavos", checkoutId, builtOrders.Count, checkout.TotalCents);
        return new PlacedCheckoutDto(
            checkout.Id,
            OrderMap.Method(checkout.PaymentMethod),
            checkout.SubtotalCents,
            checkout.DeliveryFeeCents,
            checkout.DiscountCents,
            checkout.TotalCents,
            builtOrders.Select(x => new PlacedCheckoutOrderDto(
                x.Order.Id,
                x.Order.SellerId,
                x.Order.SellerName,
                x.Order.Number,
                OrderMap.Status(x.Order.Status),
                OrderMap.Fulfillment(x.Order.FulfillmentMode),
                x.Order.SubtotalCents,
                x.Order.DeliveryFeeCents,
                x.Order.TotalCents)).ToList());
    }
}

public sealed record ListMyCheckoutsQuery : IQuery<IReadOnlyList<CheckoutDetailDto>>;

internal sealed class ListMyCheckoutsHandler(IOrderingStore store, ICurrentUser user, IClock clock)
    : IQueryHandler<ListMyCheckoutsQuery, IReadOnlyList<CheckoutDetailDto>>
{
    public async Task<Result<IReadOnlyList<CheckoutDetailDto>>> Handle(ListMyCheckoutsQuery request, CancellationToken cancellationToken)
    {
        var checkouts = await store.ListCustomerCheckoutsAsync(user.UserId!.Value, 30, cancellationToken);
        var now = clock.UtcNow;
        var result = new List<CheckoutDetailDto>(checkouts.Count);
        foreach (var c in checkouts)
        {
            var orders = await store.ListOrdersByCheckoutAsync(c.Id, cancellationToken);
            result.Add(new CheckoutDetailDto(
                c.Id,
                OrderMap.Method(c.PaymentMethod),
                c.SubtotalCents,
                c.DeliveryFeeCents,
                c.DiscountCents,
                c.TotalCents,
                c.CreatedAt,
                orders.Select(o => OrderMap.Customer(o, now)).ToList()));
        }

        return result;
    }
}

public sealed record GetMyCheckoutQuery(Guid CheckoutId) : IQuery<CheckoutDetailDto>;

internal sealed class GetMyCheckoutHandler(IOrderingStore store, ICurrentUser user, IClock clock)
    : IQueryHandler<GetMyCheckoutQuery, CheckoutDetailDto>
{
    public async Task<Result<CheckoutDetailDto>> Handle(GetMyCheckoutQuery request, CancellationToken cancellationToken)
    {
        var checkout = await store.GetCheckoutAsync(request.CheckoutId, cancellationToken);
        if (checkout is null || checkout.CustomerId != user.UserId)
        {
            return OrderingErrors.CheckoutNotFound;
        }

        var orders = await store.ListOrdersByCheckoutAsync(checkout.Id, cancellationToken);
        var now = clock.UtcNow;
        return new CheckoutDetailDto(
            checkout.Id,
            OrderMap.Method(checkout.PaymentMethod),
            checkout.SubtotalCents,
            checkout.DeliveryFeeCents,
            checkout.DiscountCents,
            checkout.TotalCents,
            checkout.CreatedAt,
            orders.Select(o => OrderMap.Customer(o, now)).ToList());
    }
}
