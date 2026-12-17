using System.Security.Cryptography;
using System.Text;
using Mawi.Market.Application.Abstractions;
using Mawi.Market.Application.Events;
using Mawi.Market.Application.Messaging;
using Mawi.Market.Modules.Catalog.Contracts;
using Mawi.Market.Modules.Geo.Contracts;
using Mawi.Market.Modules.Identity.Contracts;
using Mawi.Market.Modules.Ordering.Contracts;
using Mawi.Market.Modules.Ordering.Domain;
using Mawi.Market.Modules.Partners.Contracts;
using Mawi.Market.Modules.Payments.Contracts;
using Mawi.Market.Modules.Sellers.Contracts;
using Mawi.Market.SharedKernel.Results;
using Mawi.Market.SharedKernel.Time;
using Microsoft.Extensions.Logging;

namespace Mawi.Market.Modules.Ordering.Application;

public interface IOrderingStore
{
    Task<Cart?> GetCartAsync(Guid customerId, CancellationToken cancellationToken);

    /// <summary>Pedido do consumidor (ignora o filtro de loja; só devolve se for dele).</summary>
    Task<Order?> GetCustomerOrderAsync(Guid orderId, Guid customerId, CancellationToken cancellationToken);

    /// <summary>Pedido da loja do contexto (filtro global de dono).</summary>
    Task<Order?> GetSellerOrderAsync(Guid orderId, CancellationToken cancellationToken);

    /// <summary>Pedido de qualquer loja, para outros módulos e rotinas (quem chama põe a loja no contexto antes de gravar).</summary>
    Task<Order?> GetOrderOfAnyAsync(Guid orderId, CancellationToken cancellationToken);

    Task<IReadOnlyList<Order>> ListCustomerOrdersAsync(Guid customerId, int take, CancellationToken cancellationToken);

    Task<IReadOnlyList<Order>> ListSellerOrdersAsync(bool active, DateTimeOffset since, CancellationToken cancellationToken);

    Task<int> NextNumberAsync(Guid sellerId, DateOnly localDate, CancellationToken cancellationToken);

    Task<int> CountExpiredAsync(Guid sellerId, DateOnly localDate, CancellationToken cancellationToken);

    Task<IReadOnlyList<Order>> ListPastAcceptDeadlineAsync(DateTimeOffset now, CancellationToken cancellationToken);

    Task<IReadOnlyList<Order>> ListWithSubstitutionAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<Order>> ListUnpaidSinceAsync(DateTimeOffset before, CancellationToken cancellationToken);

    Task<StoreOrderSettings?> GetSettingsOfAnyAsync(Guid sellerId, CancellationToken cancellationToken);

    Task<MarketCart?> GetMarketCartAsync(Guid customerId, CancellationToken cancellationToken);

    Task<Domain.Checkout?> GetCheckoutAsync(Guid checkoutId, CancellationToken cancellationToken);

    Task<IReadOnlyList<Domain.Checkout>> ListCustomerCheckoutsAsync(Guid customerId, int take, CancellationToken cancellationToken);

    Task<IReadOnlyList<Order>> ListOrdersByCheckoutAsync(Guid checkoutId, CancellationToken cancellationToken);

    Task<IReadOnlyList<Order>> ListSellerOrdersSinceAsync(DateTimeOffset since, CancellationToken cancellationToken);

    Task<ReturnRequest?> GetReturnByOrderAsync(Guid orderId, CancellationToken cancellationToken);

    Task<ReturnRequest?> GetReturnOfAnyAsync(Guid returnId, CancellationToken cancellationToken);

    Task<ReturnRequest?> GetSellerReturnAsync(Guid returnId, CancellationToken cancellationToken);

    Task<IReadOnlyList<ReturnRequest>> ListCustomerReturnsAsync(Guid customerId, int take, CancellationToken cancellationToken);

    Task<IReadOnlyList<ReturnRequest>> ListSellerReturnsAsync(ReturnStatus? status, int take, CancellationToken cancellationToken);

    Task<IReadOnlyList<ReturnRequest>> ListReturnsPastReviewDeadlineAsync(DateTimeOffset now, CancellationToken cancellationToken);

    Task<IReadOnlyList<ReturnRequest>> ListReturnsPastConfirmDeadlineAsync(DateTimeOffset now, CancellationToken cancellationToken);

    void Add(Cart cart);

    void Add(MarketCart cart);

    void Add(Domain.Checkout checkout);

    void Add(Order order);

    void Add(StoreOrderSettings settings);

    void Add(ReturnRequest request);

    Task SaveChangesAsync(CancellationToken cancellationToken);
}

/// <summary>Parâmetros de pedido (RN-ORD-06, RN-DLV-07). Por cidade quando houver mais de uma.</summary>
public sealed class OrderingOptions
{
    public const string Section = "Ordering";

    public int AcceptMinutes { get; set; } = 8;

    public int ExpirationsToPause { get; set; } = 3;

    public int AutoPauseMinutes { get; set; } = 30;

    public long DeliveryCodeFromCents { get; set; } = 10_000;

    /// <summary>Pedido pelo app sem pagamento depois disso é cancelado (o Pix vence em 15 min, RN-PAY-05).</summary>
    public int UnpaidMinutes { get; set; } = 20;

    /// <summary>Prazo de aceite em Lojas (RN-MKT-05; padrão 2 h = 120 min).</summary>
    public int MarketAcceptMinutes { get; set; } = 120;

    /// <summary>Janela do direito de arrependimento após entrega (CDC art. 49, RN-MKT-07).</summary>
    public int RegretWindowDays { get; set; } = 7;

    /// <summary>Janela de autoatendimento para defeito ou item errado.</summary>
    public int DefectWindowDays { get; set; } = 30;

    /// <summary>Prazo da loja para analisar devolução por defeito antes de aprovação automática.</summary>
    public int ReturnStoreReviewHours { get; set; } = 48;

    /// <summary>Prazo da loja para confirmar recebimento da devolução antes do reembolso automático (CA-MKT-03).</summary>
    public int ReturnStoreConfirmDays { get; set; } = 7;

    /// <summary>Minutos sem aceite do integrador antes de destacar o pedido para aceite manual no Portal (RN-INT-02).</summary>
    public int PartnerFallbackDeliveryMinutes { get; set; } = 4;

    /// <summary>Minutos sem aceite do integrador em Lojas antes de destacar o pedido no Portal (RN-INT-02).</summary>
    public int PartnerFallbackMarketMinutes { get; set; } = 30;
}

// ---------- DTOs ----------

public sealed record CartLineDto(
    Guid Id,
    Guid ItemId,
    string Name,
    Guid? SizeId,
    string? SizeName,
    IReadOnlyList<Guid> OptionIds,
    IReadOnlyList<string> Options,
    Guid? SecondFlavorId,
    string? SecondFlavorName,
    int Quantity,
    string? Notes,
    long? UnitPriceCents,
    long? TotalCents,
    string? Problem,
    Guid? VariantId = null);

public sealed record CartDto(Guid? SellerId, string? SellerName, string? SellerSlug, string? StoreState, IReadOnlyList<CartLineDto> Lines, long SubtotalCents, int ItemCount);

public sealed record CheckoutQuoteDto(long SubtotalCents, long DeliveryFeeCents, long TotalCents, int EtaMinutes, long MinimumOrderCents, IReadOnlyList<string> PaymentMethods, bool RequiresDeliveryCode);

public sealed record PlacedOrderDto(Guid Id, int Number, string Status, long TotalCents, bool PriceChanged);

public sealed record OrderLineDto(Guid Id, string Name, string? SizeName, string? SecondFlavorName, IReadOnlyList<string> Options, int Quantity, long UnitPriceCents, long TotalCents, string? Notes, bool Removed, string? RemovedReason);

public sealed record SubstitutionDto(Guid LineId, string OriginalName, string ReplacementName, long ReplacementUnitPriceCents, DateTimeOffset ExpiresAt);

public sealed record OrderEventDto(DateTimeOffset At, string Action, string? Note);

public sealed record OrderDto(
    Guid Id,
    int Number,
    Guid SellerId,
    string SellerName,
    string Status,
    string PaymentMethod,
    IReadOnlyList<OrderLineDto> Lines,
    long SubtotalCents,
    long DeliveryFeeCents,
    long TotalCents,
    string AddressText,
    string? AddressReference,
    string? Notes,
    DateTimeOffset PlacedAt,
    DateTimeOffset? AcceptDeadline,
    DateTimeOffset? PromisedAt,
    string? DeliveryCode,
    string? CancelReason,
    SubstitutionDto? Substitution,
    IReadOnlyList<OrderEventDto> History,
    bool CanCancel,
    Guid? CheckoutId = null,
    string FulfillmentMode = "delivery",
    bool IsRetail = false);

public sealed record SellerOrderDto(
    Guid Id,
    int Number,
    string Status,
    string PaymentMethod,
    IReadOnlyList<OrderLineDto> Lines,
    long SubtotalCents,
    long DeliveryFeeCents,
    long TotalCents,
    string? CustomerName,
    string? CustomerPhone,
    string AddressText,
    string? AddressReference,
    string? Notes,
    DateTimeOffset PlacedAt,
    DateTimeOffset? AcceptDeadline,
    DateTimeOffset? PromisedAt,
    int? PrepMinutes,
    bool RequiresDeliveryCode,
    string? CancelReason,
    SubstitutionDto? Substitution,
    IReadOnlyList<OrderEventDto> History,
    Guid? CheckoutId = null,
    string FulfillmentMode = "delivery",
    bool PartnerFallback = false,
    string? FiscalKey = null);

public sealed record OrderSettingsDto(long MinimumOrderCents, bool AcceptsCashOnDelivery, bool AcceptsCardOnDelivery, int DefaultPrepMinutes, bool AcceptsOnline);

public sealed record RepurchaseDto(Guid SellerId, string SellerName, Guid LastOrderId, DateTimeOffset LastOrderAt, int AverageIntervalDays, DateTimeOffset DueAt, bool IsDue);

public sealed record TimeoutsResultDto(int Expired, int SubstitutionsResolved, int UnpaidCancelled, int ReturnsAutoApproved = 0, int ReturnsAutoRefunded = 0);

internal static class OrderMap
{
    public static readonly TimeZoneInfo Zone = TimeZoneInfo.FindSystemTimeZoneById(SellersModuleInfo.PilotTimeZone);

    public static DateOnly LocalDate(DateTimeOffset utc) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(utc, Zone).DateTime);

    public static string Snake(string pascal)
    {
        var sb = new StringBuilder();
        for (var i = 0; i < pascal.Length; i++)
        {
            if (char.IsUpper(pascal[i]) && i > 0)
            {
                sb.Append('_');
            }

            sb.Append(char.ToLowerInvariant(pascal[i]));
        }

        return sb.ToString();
    }

    public static string Status(OrderStatus status) => Snake(status.ToString());

    public static string Method(PaymentMethod method) => Snake(method.ToString());

    public static PaymentMethod? ParseMethod(string? value) => value switch
    {
        PaymentMethodNames.Pix => PaymentMethod.Pix,
        PaymentMethodNames.Card => PaymentMethod.Card,
        PaymentMethodNames.CashOnDelivery => PaymentMethod.CashOnDelivery,
        PaymentMethodNames.CardOnDelivery => PaymentMethod.CardOnDelivery,
        _ => null,
    };

    public static OrderLineDto Line(OrderLine l) => new(l.Id, l.Name, l.SizeName, l.SecondFlavorName, l.Options.Select(o => o.Name).ToList(), l.Quantity, l.UnitPriceCents, l.TotalCents, l.Notes, l.Removed, l.RemovedReason);

    public static SubstitutionDto? Substitution(Order o) => o.PendingSubstitution is { } s
        ? new SubstitutionDto(s.LineId, o.Lines.First(l => l.Id == s.LineId).Name, s.ReplacementName, s.ReplacementUnitPriceCents, s.ExpiresAt)
        : null;

    public static IReadOnlyList<OrderEventDto> History(Order o) => o.History.Select(h => new OrderEventDto(h.At, h.Action, h.Note)).ToList();

    public static string Fulfillment(FulfillmentMode mode) => Snake(mode.ToString());

    public static FulfillmentMode? ParseFulfillment(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        "delivery" => FulfillmentMode.Delivery,
        "pickup" => FulfillmentMode.Pickup,
        _ => null,
    };

    public static OrderDto Customer(Order o, DateTimeOffset now) => new(
        o.Id, o.Number, o.SellerId, o.SellerName, Status(o.Status), Method(o.PaymentMethod),
        o.Lines.Select(Line).ToList(), o.SubtotalCents, o.DeliveryFeeCents, o.TotalCents,
        o.Address.Text, o.Address.Reference, o.Notes, o.PlacedAt, o.AcceptDeadline, o.PromisedAt,
        o.IsActive && o.Status != OrderStatus.AwaitingPayment ? o.DeliveryCode : null,
        o.CancelReason, Substitution(o), History(o),
        o.Status is OrderStatus.AwaitingPayment or OrderStatus.AwaitingAcceptance || (o.IsActive && o.PromisedAt is { } p && now > p.AddMinutes(Order.LateCancelToleranceMinutes)),
        o.CheckoutId,
        Fulfillment(o.FulfillmentMode),
        o.IsRetail);

    /// <summary>Telefone e nome visíveis à loja só com o pedido ativo e até 24 h depois (SPEC-ORD-001 §6.7).</summary>
    public static SellerOrderDto Seller(Order o, DateTimeOffset now, bool partnerFallback = false)
    {
        var showContact = o.IsActive || (o.FinishedAt is { } f && now < f.AddHours(24));
        return new SellerOrderDto(
            o.Id, o.Number, Status(o.Status), Method(o.PaymentMethod), o.Lines.Select(Line).ToList(), o.SubtotalCents, o.DeliveryFeeCents, o.TotalCents,
            o.CustomerName, showContact ? o.CustomerPhone : Mask(o.CustomerPhone),
            showContact ? o.Address.Text : "Endereço oculto (pedido encerrado)", showContact ? o.Address.Reference : null,
            o.Notes, o.PlacedAt, o.AcceptDeadline, o.PromisedAt, o.PrepMinutes, o.DeliveryCode is not null, o.CancelReason, Substitution(o), History(o),
            o.CheckoutId, Fulfillment(o.FulfillmentMode), partnerFallback, o.FiscalKey);
    }

    public static bool IsPartnerFallback(Order o, PartnerOrderFallbackInfo info, OrderingOptions options, DateTimeOffset now)
    {
        if (!info.HasOrdersIntegration || o.Status != OrderStatus.AwaitingAcceptance)
        {
            return false;
        }

        if (info.FailedWebhookOrderIds.Contains(o.Id))
        {
            return true;
        }

        var threshold = TimeSpan.FromMinutes(o.IsRetail ? options.PartnerFallbackMarketMinutes : options.PartnerFallbackDeliveryMinutes);
        var arrivedAt = o.History.LastOrDefault(h => h.Action == "paid")?.At ?? o.PlacedAt;
        return now - arrivedAt >= threshold;
    }

    private static string? Mask(string? phone) => phone is null ? null : phone.Length <= 4 ? "••••" : $"••••-{phone[^4..]}";
}

/// <summary>Quem da equipe pode fazer cada ação no pedido (RN-ORD-05).</summary>
internal static class Staff
{
    public static readonly string[] Front = [SellerRoleNames.Owner, SellerRoleNames.Manager, SellerRoleNames.Attendant];
    public static readonly string[] Kitchen = [SellerRoleNames.Owner, SellerRoleNames.Manager, SellerRoleNames.Attendant, SellerRoleNames.Kitchen];
    public static readonly string[] Viewers = [SellerRoleNames.Owner, SellerRoleNames.Manager, SellerRoleNames.Attendant, SellerRoleNames.Kitchen, SellerRoleNames.Finance];
    public static readonly string[] Editors = [SellerRoleNames.Owner, SellerRoleNames.Manager];

    public static async Task<Result<(Guid SellerId, Guid AccountId)>> CheckAsync(ISellerContext context, ICurrentUser user, ISellerDirectory sellers, string[] allowed, CancellationToken cancellationToken)
    {
        if (context.SellerId is not { } sellerId || user.UserId is not { } accountId)
        {
            return OrderingErrors.RoleForbidden;
        }

        var role = await sellers.GetRoleAsync(sellerId, accountId, cancellationToken);
        return role is not null && allowed.Contains(role) ? (sellerId, accountId) : OrderingErrors.RoleForbidden;
    }
}

/// <summary>Estorno e liquidação depois de gravar o pedido (SPEC-PAY-001).</summary>
internal sealed class Money(IOrderSettlement settlement)
{
    public async Task RefundAsync(Order order, RefundDue refund, CancellationToken cancellationToken)
    {
        if (refund.AmountCents > 0 && order.PaymentMethod.IsOnline())
        {
            await settlement.RefundAsync(order.Id, refund.AmountCents, refund.Reason, cancellationToken);
        }
    }
}

// ---------- Carrinho ----------

public sealed record GetCartQuery : IQuery<CartDto>;

internal sealed class CartView(IMenuPricing pricing, ISellerDirectory sellers, IStoreAvailability availability)
{
    public async Task<CartDto> BuildAsync(Cart? cart, CancellationToken cancellationToken)
    {
        if (cart is null || cart.SellerId is not { } sellerId || cart.Lines.Count == 0)
        {
            return new CartDto(null, null, null, null, [], 0, 0);
        }

        var seller = await sellers.FindVisibleAsync(sellerId, cancellationToken);
        var status = await availability.GetStatusAsync(sellerId, cancellationToken);
        var lines = new List<CartLineDto>();
        foreach (var line in cart.Lines)
        {
            var priced = await pricing.PriceAsync([new PriceLineRequest(line.ItemId, line.SizeId, line.OptionIds, line.SecondFlavorId, line.VariantId, line.Quantity)], status.IsOpen, cancellationToken);
            var p = priced.IsSuccess ? priced.Value[0] : null;
            lines.Add(new CartLineDto(
                line.Id, line.ItemId, p?.Name ?? line.Name, line.SizeId, p?.SizeName, line.OptionIds, p?.Options.Select(o => o.Name).ToList() ?? [],
                line.SecondFlavorId, p?.SecondFlavorName, line.Quantity, line.Notes,
                p?.UnitPriceCents, p is null ? null : p.UnitPriceCents * line.Quantity, priced.IsSuccess ? null : priced.Error.Message, line.VariantId ?? p?.VariantId));
        }

        return new CartDto(sellerId, seller?.TradeName, seller?.Slug, status.State, lines, lines.Sum(l => l.TotalCents ?? 0), lines.Sum(l => l.Quantity));
    }
}

internal sealed class GetCartHandler(IOrderingStore store, ICurrentUser user, CartView view) : IQueryHandler<GetCartQuery, CartDto>
{
    public async Task<Result<CartDto>> Handle(GetCartQuery request, CancellationToken cancellationToken) =>
        await view.BuildAsync(await store.GetCartAsync(user.UserId!.Value, cancellationToken), cancellationToken);
}

/// <summary>Inclui ou altera uma linha (validada na hora pelo catálogo). Outra loja só com <c>ReplaceCart</c> (RN-ORD-01).</summary>
public sealed record PutCartLineCommand(Guid? LineId, Guid ItemId, Guid? SizeId, IReadOnlyList<Guid>? OptionIds, Guid? SecondFlavorId, int Quantity, string? Notes, bool ReplaceCart = false, Guid? VariantId = null) : ICommand<CartDto>;

internal sealed class PutCartLineHandler(IOrderingStore store, ICurrentUser user, IMenuPricing pricing, ISellerDirectory sellers, CartView view) : ICommandHandler<PutCartLineCommand, CartDto>
{
    public async Task<Result<CartDto>> Handle(PutCartLineCommand request, CancellationToken cancellationToken)
    {
        var customerId = user.UserId!.Value;
        var options = request.OptionIds?.Distinct().ToList() ?? [];

        // Só preço e combinação: a loja pode estar fechada agora e o cliente montar o pedido para depois.
        var priced = await pricing.PriceAsync([new PriceLineRequest(request.ItemId, request.SizeId, options, request.SecondFlavorId, request.VariantId, request.Quantity)], storeOpen: true, cancellationToken);
        if (priced.IsFailure)
        {
            return priced.Error;
        }

        var line = priced.Value[0];
        if (await sellers.FindVisibleAsync(line.SellerId, cancellationToken) is null)
        {
            return OrderingErrors.StoreClosed;
        }

        var cart = await store.GetCartAsync(customerId, cancellationToken);
        if (cart is null)
        {
            cart = Cart.For(customerId);
            store.Add(cart);
        }

        var put = cart.Put(line.SellerId, new CartLine(request.LineId ?? Guid.CreateVersion7(), request.ItemId, line.Name, request.SizeId, options, request.SecondFlavorId, request.Quantity, request.Notes, line.VariantId), request.ReplaceCart);
        if (put.IsFailure)
        {
            return put.Error;
        }

        await store.SaveChangesAsync(cancellationToken);
        return await view.BuildAsync(cart, cancellationToken);
    }
}

public sealed record RemoveCartLineCommand(Guid LineId) : ICommand<CartDto>;

internal sealed class RemoveCartLineHandler(IOrderingStore store, ICurrentUser user, CartView view) : ICommandHandler<RemoveCartLineCommand, CartDto>
{
    public async Task<Result<CartDto>> Handle(RemoveCartLineCommand request, CancellationToken cancellationToken)
    {
        var cart = await store.GetCartAsync(user.UserId!.Value, cancellationToken);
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

public sealed record ClearCartCommand : ICommand;

internal sealed class ClearCartHandler(IOrderingStore store, ICurrentUser user) : ICommandHandler<ClearCartCommand>
{
    public async Task<Result> Handle(ClearCartCommand request, CancellationToken cancellationToken)
    {
        if (await store.GetCartAsync(user.UserId!.Value, cancellationToken) is { } cart)
        {
            cart.Clear();
            await store.SaveChangesAsync(cancellationToken);
        }

        return Result.Success();
    }
}

// ---------- Checkout ----------

internal sealed record CheckoutPlan(
    Cart Cart,
    VisibleSellerRef Seller,
    IReadOnlyList<OrderLine> Lines,
    CustomerAddressRef Address,
    DeliveryQuote Quote,
    StoreOrderSettings Settings,
    bool AcceptsOnline,
    bool RequiresCode)
{
    public long SubtotalCents => Lines.Sum(l => l.TotalCents);

    public long TotalCents => SubtotalCents + (Quote.FeeCents ?? 0);

    public IReadOnlyList<string> Methods =>
        [
            .. AcceptsOnline ? new[] { PaymentMethodNames.Pix, PaymentMethodNames.Card } : [],
            .. Settings.AcceptsCashOnDelivery ? new[] { PaymentMethodNames.CashOnDelivery } : [],
            .. Settings.AcceptsCardOnDelivery ? new[] { PaymentMethodNames.CardOnDelivery } : [],
        ];
}

/// <summary>Monta e valida o checkout inteiro no servidor (RN-ORD-02 a 04, RN-ORD-09).</summary>
internal sealed class Checkout(
    IOrderingStore store,
    ICurrentUser user,
    IMenuPricing pricing,
    ISellerDirectory sellers,
    IStoreAvailability availability,
    ICustomerAddresses addresses,
    IDeliveryQuotes quotes,
    IAccountDirectory accounts,
    IOrderSettlement settlement,
    OrderingOptions options,
    IClock clock)
{
    public async Task<Result<CheckoutPlan>> PlanAsync(Guid addressId, CancellationToken cancellationToken)
    {
        var customerId = user.UserId!.Value;
        var cart = await store.GetCartAsync(customerId, cancellationToken);
        if (cart is not { SellerId: { } sellerId } || cart.Lines.Count == 0)
        {
            return OrderingErrors.CartEmpty;
        }

        var seller = await sellers.FindVisibleAsync(sellerId, cancellationToken);
        if (seller is null || !(await availability.GetStatusAsync(sellerId, cancellationToken)).IsOpen)
        {
            return OrderingErrors.StoreClosed;
        }

        var address = await addresses.GetAsync(customerId, addressId, cancellationToken);
        if (address is null)
        {
            return Error.NotFound("geo.address_not_found", "Endereço não encontrado.");
        }

        var quote = await quotes.QuoteAsync(sellerId, address.Latitude, address.Longitude, cancellationToken);
        if (!quote.Delivers)
        {
            return Error.Validation("geo.out_of_area", "A loja não entrega nesse endereço.");
        }

        var priced = await pricing.PriceAsync(cart.Lines.Select(l => new PriceLineRequest(l.ItemId, l.SizeId, l.OptionIds, l.SecondFlavorId, l.VariantId, l.Quantity)).ToList(), storeOpen: true, cancellationToken);
        if (priced.IsFailure)
        {
            return priced.Error;
        }

        var lines = cart.Lines.Zip(priced.Value, (c, p) => new OrderLine(
            Guid.CreateVersion7(), c.ItemId, c.SizeId, c.SecondFlavorId, p.Name, p.SizeName, p.SecondFlavorName,
            p.Options.Select(o => new OrderOption(o.Id, o.Name, o.PriceCents)).ToList(), c.Quantity, p.UnitPriceCents, c.Notes,
            p.Attributes.ToDictionary(), p.MinimumAge, VariantId: p.VariantId)).ToList();

        if (lines.Max(l => l.MinimumAge) is { } minimumAge)
        {
            var birth = await accounts.GetBirthDateAsync(customerId, cancellationToken);
            if (birth is null)
            {
                return OrderingErrors.AgeRequired;
            }

            if (birth.Value.AddYears(minimumAge) > OrderMap.LocalDate(clock.UtcNow))
            {
                return OrderingErrors.Underage;
            }
        }

        var settings = await store.GetSettingsOfAnyAsync(sellerId, cancellationToken) ?? StoreOrderSettings.Default(sellerId);
        if (lines.Sum(l => l.TotalCents) < settings.MinimumOrderCents)
        {
            return OrderingErrors.BelowMinimum;
        }

        var subtotal = lines.Sum(l => l.TotalCents);
        var requiresCode = subtotal + (quote.FeeCents ?? 0) >= options.DeliveryCodeFromCents
            || lines.Any(l => l.MinimumAge is not null)
            || lines.Any(l => l.Attributes.ContainsKey("troca"));

        return new CheckoutPlan(cart, seller, lines, address, quote, settings, await settlement.AcceptsOnlineAsync(sellerId, cancellationToken), requiresCode);
    }
}

public sealed record QuoteCheckoutQuery(Guid AddressId) : IQuery<CheckoutQuoteDto>;

internal sealed class QuoteCheckoutHandler(Checkout checkout) : IQueryHandler<QuoteCheckoutQuery, CheckoutQuoteDto>
{
    public async Task<Result<CheckoutQuoteDto>> Handle(QuoteCheckoutQuery request, CancellationToken cancellationToken)
    {
        var plan = await checkout.PlanAsync(request.AddressId, cancellationToken);
        if (plan.IsFailure)
        {
            return plan.Error;
        }

        var p = plan.Value;
        return new CheckoutQuoteDto(p.SubtotalCents, p.Quote.FeeCents ?? 0, p.TotalCents, p.Quote.EtaMinutes ?? 0, p.Settings.MinimumOrderCents, p.Methods, p.RequiresCode);
    }
}

/// <summary>Fecha o pedido (Idempotency-Key na rota, RN-ORD-11). Preço sempre o atual (CA-ORD-02).</summary>
public sealed record PlaceOrderCommand(Guid AddressId, string PaymentMethod, string? Notes, long? ExpectedTotalCents) : ICommand<PlacedOrderDto>;

internal sealed class PlaceOrderHandler(
    Checkout checkout,
    IOrderingStore store,
    IInventoryService inventory,
    ICurrentUser user,
    IAccountDirectory accounts,
    IOrderSettlement settlement,
    ISellerContextSetter scope,
    IEventBus bus,
    OrderingOptions options,
    IClock clock)
    : ICommandHandler<PlaceOrderCommand, PlacedOrderDto>
{
    public async Task<Result<PlacedOrderDto>> Handle(PlaceOrderCommand request, CancellationToken cancellationToken)
    {
        if (request.Notes is { Length: > 300 })
        {
            return OrderingErrors.NotesTooLong;
        }

        var planned = await checkout.PlanAsync(request.AddressId, cancellationToken);
        if (planned.IsFailure)
        {
            return planned.Error;
        }

        var plan = planned.Value;
        if (OrderMap.ParseMethod(request.PaymentMethod) is not { } method || !plan.Methods.Contains(OrderMap.Method(method)))
        {
            return OrderingErrors.PaymentMethodInvalid;
        }

        var customerId = user.UserId!.Value;
        var now = clock.UtcNow;
        var date = OrderMap.LocalDate(now);
        var summary = (await accounts.GetSummariesAsync([customerId], cancellationToken)).FirstOrDefault();
        var order = Order.Place(
            new PlaceOrderData(
                plan.Seller.Id,
                plan.Seller.TradeName,
                customerId,
                summary?.Name,
                await accounts.GetPhoneAsync(customerId, cancellationToken),
                await store.NextNumberAsync(plan.Seller.Id, date, cancellationToken),
                date,
                plan.Lines,
                plan.Quote.FeeCents ?? 0,
                plan.Quote.EtaMinutes ?? 0,
                new DeliveryAddress(plan.Address.Id, plan.Address.Text, plan.Address.Reference, plan.Address.Latitude, plan.Address.Longitude),
                method,
                request.Notes,
                plan.RequiresCode ? RandomNumberGenerator.GetInt32(0, 10_000).ToString("D4", System.Globalization.CultureInfo.InvariantCulture) : null,
                await settlement.CommissionBpsAsync(plan.Seller.Id, cancellationToken)),
            now,
            options.AcceptMinutes);

        var stockLines = plan.Lines
            .Where(l => l.VariantId is not null)
            .Select(l => new StockReservationLine(l.VariantId!.Value, l.Quantity))
            .ToList();
        if (stockLines.Count > 0)
        {
            var reserved = await inventory.ReserveAsync(order.Id, order.SellerId, stockLines, now.AddMinutes(options.UnpaidMinutes), cancellationToken);
            if (reserved.IsFailure)
            {
                return reserved.Error;
            }
        }

        // Pedido é da loja: grava com a loja no contexto (o consumidor nunca escolhe a loja de outro pedido).
        scope.SetSeller(plan.Seller.Id);
        store.Add(order);
        plan.Cart.Clear();
        bus.Publish(new OrderPlacedIntegrationEvent(order.Id, order.SellerId, customerId, order.Number, order.TotalCents, OrderMap.Method(method)));
        try
        {
            await store.SaveChangesAsync(cancellationToken);
        }
        catch
        {
            if (stockLines.Count > 0)
            {
                await inventory.ReleaseAsync(order.Id, CancellationToken.None);
            }

            throw;
        }

        if (stockLines.Count > 0 && !method.IsOnline())
        {
            await inventory.CommitAsync(order.Id, cancellationToken);
        }

        return new PlacedOrderDto(order.Id, order.Number, OrderMap.Status(order.Status), order.TotalCents, request.ExpectedTotalCents is { } expected && expected != order.TotalCents);
    }
}

// ---------- Pedidos do consumidor ----------

public sealed record ListMyOrdersQuery : IQuery<IReadOnlyList<OrderDto>>;

internal sealed class ListMyOrdersHandler(IOrderingStore store, ICurrentUser user, IClock clock) : IQueryHandler<ListMyOrdersQuery, IReadOnlyList<OrderDto>>
{
    public async Task<Result<IReadOnlyList<OrderDto>>> Handle(ListMyOrdersQuery request, CancellationToken cancellationToken) =>
        (await store.ListCustomerOrdersAsync(user.UserId!.Value, 50, cancellationToken)).Select(o => OrderMap.Customer(o, clock.UtcNow)).ToList();
}

public sealed record GetMyOrderQuery(Guid Id) : IQuery<OrderDto>;

internal sealed class GetMyOrderHandler(IOrderingStore store, ICurrentUser user, IClock clock) : IQueryHandler<GetMyOrderQuery, OrderDto>
{
    public async Task<Result<OrderDto>> Handle(GetMyOrderQuery request, CancellationToken cancellationToken) =>
        await store.GetCustomerOrderAsync(request.Id, user.UserId!.Value, cancellationToken) is { } order
            ? OrderMap.Customer(order, clock.UtcNow)
            : OrderingErrors.OrderNotFound;
}

public sealed record CancelMyOrderCommand(Guid Id, string? Reason) : ICommand<OrderDto>;

internal sealed class CancelMyOrderHandler(IOrderingStore store, IInventoryService inventory, ICurrentUser user, ISellerContextSetter scope, Money money, IEventBus bus, IClock clock) : ICommandHandler<CancelMyOrderCommand, OrderDto>
{
    public async Task<Result<OrderDto>> Handle(CancelMyOrderCommand request, CancellationToken cancellationToken)
    {
        var order = await store.GetCustomerOrderAsync(request.Id, user.UserId!.Value, cancellationToken);
        if (order is null)
        {
            return OrderingErrors.OrderNotFound;
        }

        var cancelled = order.CancelByCustomer(request.Reason, clock.UtcNow);
        if (cancelled.IsFailure)
        {
            return cancelled.Error;
        }

        scope.SetSeller(order.SellerId);
        bus.Publish(new OrderStatusChangedIntegrationEvent(order.Id, order.SellerId, order.CustomerId, OrderMap.Status(order.Status), order.Number));
        await store.SaveChangesAsync(cancellationToken);
        await inventory.ReleaseAsync(order.Id, cancellationToken);
        await money.RefundAsync(order, cancelled.Value, cancellationToken);
        return OrderMap.Customer(order, clock.UtcNow);
    }
}

/// <summary>Resposta à troca proposta pela loja (RN-DLV-06).</summary>
public sealed record AnswerSubstitutionCommand(Guid Id, bool Accept) : ICommand<OrderDto>;

internal sealed class AnswerSubstitutionHandler(IOrderingStore store, ICurrentUser user, ISellerContextSetter scope, Money money, IClock clock) : ICommandHandler<AnswerSubstitutionCommand, OrderDto>
{
    public async Task<Result<OrderDto>> Handle(AnswerSubstitutionCommand request, CancellationToken cancellationToken)
    {
        var order = await store.GetCustomerOrderAsync(request.Id, user.UserId!.Value, cancellationToken);
        if (order is null)
        {
            return OrderingErrors.OrderNotFound;
        }

        var answered = order.AnswerSubstitution(request.Accept, clock.UtcNow);
        if (answered.IsFailure)
        {
            return answered.Error;
        }

        scope.SetSeller(order.SellerId);
        await store.SaveChangesAsync(cancellationToken);
        await money.RefundAsync(order, answered.Value, cancellationToken);
        return OrderMap.Customer(order, clock.UtcNow);
    }
}

/// <summary>"Pedir de novo" (RN-DLV1-07): o carrinho volta com os itens do pedido; os preços são os de agora.</summary>
public sealed record ReorderCommand(Guid Id) : ICommand<CartDto>;

internal sealed class ReorderHandler(IOrderingStore store, ICurrentUser user, CartView view) : ICommandHandler<ReorderCommand, CartDto>
{
    public async Task<Result<CartDto>> Handle(ReorderCommand request, CancellationToken cancellationToken)
    {
        var customerId = user.UserId!.Value;
        var order = await store.GetCustomerOrderAsync(request.Id, customerId, cancellationToken);
        if (order is null)
        {
            return OrderingErrors.OrderNotFound;
        }

        var cart = await store.GetCartAsync(customerId, cancellationToken);
        if (cart is null)
        {
            cart = Cart.For(customerId);
            store.Add(cart);
        }

        cart.Clear();
        foreach (var line in order.Lines.Where(l => !l.Removed))
        {
            cart.Put(order.SellerId, new CartLine(Guid.CreateVersion7(), line.ItemId, line.Name, line.SizeId, line.Options.Select(o => o.Id).ToList(), line.SecondFlavorId, line.Quantity, line.Notes, line.VariantId), replaceCart: true);
        }

        await store.SaveChangesAsync(cancellationToken);
        return await view.BuildAsync(cart, cancellationToken);
    }
}

/// <summary>Lembrete de recompra (RN-GAS-04): último pedido entregue + intervalo médio, a partir de 2 pedidos na mesma loja.</summary>
public sealed record GetRepurchaseQuery : IQuery<IReadOnlyList<RepurchaseDto>>;

internal sealed class GetRepurchaseHandler(IOrderingStore store, ICurrentUser user, IClock clock) : IQueryHandler<GetRepurchaseQuery, IReadOnlyList<RepurchaseDto>>
{
    public async Task<Result<IReadOnlyList<RepurchaseDto>>> Handle(GetRepurchaseQuery request, CancellationToken cancellationToken)
    {
        var now = clock.UtcNow;
        var delivered = (await store.ListCustomerOrdersAsync(user.UserId!.Value, 200, cancellationToken)).Where(o => o.Status == OrderStatus.Delivered);
        var result = new List<RepurchaseDto>();
        foreach (var bySeller in delivered.GroupBy(o => o.SellerId))
        {
            var dates = bySeller.Select(o => o.PlacedAt).OrderBy(d => d).ToList();
            if (dates.Count < 2)
            {
                continue;
            }

            var average = TimeSpan.FromTicks((long)dates.Zip(dates.Skip(1), (a, b) => (b - a).Ticks).Average());
            var last = bySeller.MaxBy(o => o.PlacedAt)!;
            var due = last.PlacedAt + average;
            result.Add(new RepurchaseDto(bySeller.Key, last.SellerName, last.Id, last.PlacedAt, Math.Max(1, (int)Math.Round(average.TotalDays)), due, due <= now.AddDays(1)));
        }

        return result.OrderBy(r => r.DueAt).ToList();
    }
}

// ---------- Pedidos da loja ----------

public sealed record ListSellerOrdersQuery(string? Scope) : IQuery<IReadOnlyList<SellerOrderDto>>;

internal sealed class ListSellerOrdersHandler(
    IOrderingStore store,
    ISellerContext context,
    ICurrentUser user,
    ISellerDirectory sellers,
    OrderingOptions options,
    IClock clock,
    IPartnerIntegrationGuard? partnerGuard = null)
    : IQueryHandler<ListSellerOrdersQuery, IReadOnlyList<SellerOrderDto>>
{
    public async Task<Result<IReadOnlyList<SellerOrderDto>>> Handle(ListSellerOrdersQuery request, CancellationToken cancellationToken)
    {
        var staff = await Staff.CheckAsync(context, user, sellers, Staff.Viewers, cancellationToken);
        if (staff.IsFailure)
        {
            return staff.Error;
        }

        var active = request.Scope != "done";
        var now = clock.UtcNow;
        var orders = (await store.ListSellerOrdersAsync(active, now.AddDays(-30), cancellationToken))
            .Where(o => !active || o.Status != OrderStatus.AwaitingPayment)
            .ToList();
        var pendingIds = orders.Where(o => o.Status == OrderStatus.AwaitingAcceptance).Select(o => o.Id).ToList();
        var fallbackInfo = partnerGuard is not null && pendingIds.Count > 0
            ? await partnerGuard.GetOrderFallbackInfoAsync(staff.Value.SellerId, pendingIds, cancellationToken)
            : new PartnerOrderFallbackInfo(false, new HashSet<Guid>());

        return orders.Select(o => OrderMap.Seller(o, now, OrderMap.IsPartnerFallback(o, fallbackInfo, options, now))).ToList();
    }
}

public sealed record GetSellerOrderQuery(Guid Id) : IQuery<SellerOrderDto>;

internal sealed class GetSellerOrderHandler(
    IOrderingStore store,
    ISellerContext context,
    ICurrentUser user,
    ISellerDirectory sellers,
    OrderingOptions options,
    IClock clock,
    IPartnerIntegrationGuard? partnerGuard = null)
    : IQueryHandler<GetSellerOrderQuery, SellerOrderDto>
{
    public async Task<Result<SellerOrderDto>> Handle(GetSellerOrderQuery request, CancellationToken cancellationToken)
    {
        var staff = await Staff.CheckAsync(context, user, sellers, Staff.Viewers, cancellationToken);
        if (staff.IsFailure)
        {
            return staff.Error;
        }

        var order = await store.GetSellerOrderAsync(request.Id, cancellationToken);
        if (order is null)
        {
            return OrderingErrors.OrderNotFound;
        }

        var now = clock.UtcNow;
        var fallback = false;
        if (partnerGuard is not null && order.Status == OrderStatus.AwaitingAcceptance)
        {
            var info = await partnerGuard.GetOrderFallbackInfoAsync(staff.Value.SellerId, [order.Id], cancellationToken);
            fallback = OrderMap.IsPartnerFallback(order, info, options, now);
        }

        return OrderMap.Seller(order, now, fallback);
    }
}

public enum SellerOrderAction
{
    Accept,
    Reject,
    Preparing,
    Ready,
    Cancel,
    RemoveLine,
    ProposeSubstitution,
}

/// <summary>Ações da loja no pedido (RN-ORD-05 a 08). <c>PrepMinutes</c> vazio = preparo padrão da loja.</summary>
public sealed record SellerOrderCommand(Guid Id, SellerOrderAction Action, int? PrepMinutes = null, string? Reason = null, Guid? LineId = null, Guid? ReplacementItemId = null, Guid? ReplacementSizeId = null)
    : ICommand<SellerOrderDto>;

internal sealed class SellerOrderHandler(
    IOrderingStore store,
    IInventoryService inventory,
    ISellerContext context,
    ICurrentUser user,
    ISellerDirectory sellers,
    IMenuPricing pricing,
    Money money,
    IEventBus bus,
    IClock clock)
    : ICommandHandler<SellerOrderCommand, SellerOrderDto>
{
    public async Task<Result<SellerOrderDto>> Handle(SellerOrderCommand request, CancellationToken cancellationToken)
    {
        var allowed = request.Action is SellerOrderAction.Preparing or SellerOrderAction.Ready ? Staff.Kitchen : Staff.Front;
        var staff = await Staff.CheckAsync(context, user, sellers, allowed, cancellationToken);
        if (staff.IsFailure)
        {
            return staff.Error;
        }

        var order = await store.GetSellerOrderAsync(request.Id, cancellationToken);
        if (order is null)
        {
            return OrderingErrors.OrderNotFound;
        }

        var by = staff.Value.AccountId;
        var now = clock.UtcNow;
        RefundDue? refund = null;
        Result done;
        switch (request.Action)
        {
            case SellerOrderAction.Accept:
                var prep = request.PrepMinutes ?? (await store.GetSettingsOfAnyAsync(order.SellerId, cancellationToken))?.DefaultPrepMinutes ?? 30;
                done = order.Accept(by, prep, now);
                break;
            case SellerOrderAction.Reject:
                done = Capture(order.Reject(by, request.Reason ?? string.Empty, now), ref refund);
                break;
            case SellerOrderAction.Preparing:
                done = order.StartPreparing(by, now);
                break;
            case SellerOrderAction.Ready:
                done = order.MarkReady(by, now);
                break;
            case SellerOrderAction.Cancel:
                done = Capture(order.CancelByStore(by, request.Reason ?? string.Empty, now), ref refund);
                break;
            case SellerOrderAction.RemoveLine:
                done = Capture(order.RemoveLine(request.LineId ?? Guid.Empty, by, request.Reason ?? string.Empty, now), ref refund);
                break;
            default:
                if (request.ReplacementItemId is not { } replacementId)
                {
                    return Error.Validation("ordering.replacement_required", "Escolha o item para a troca.");
                }

                var priced = await pricing.PriceAsync([new PriceLineRequest(replacementId, request.ReplacementSizeId, [], null)], storeOpen: true, cancellationToken);
                if (priced.IsFailure)
                {
                    return priced.Error;
                }

                if (priced.Value[0].SellerId != order.SellerId)
                {
                    return OrderingErrors.LineNotFound;
                }

                var name = priced.Value[0].SizeName is { } size ? $"{priced.Value[0].Name} ({size})" : priced.Value[0].Name;
                done = order.ProposeSubstitution(by, request.LineId ?? Guid.Empty, replacementId, request.ReplacementSizeId, name, priced.Value[0].UnitPriceCents, now);
                break;
        }

        if (done.IsFailure)
        {
            return done.Error;
        }

        if (request.Action == SellerOrderAction.ProposeSubstitution && order.PendingSubstitution is { } sub)
        {
            bus.Publish(new SubstitutionProposedIntegrationEvent(order.Id, order.SellerId, order.CustomerId, order.Number, sub.LineId, sub.ExpiresAt));
        }
        else
        {
            bus.Publish(new OrderStatusChangedIntegrationEvent(order.Id, order.SellerId, order.CustomerId, OrderMap.Status(order.Status), order.Number));
        }

        await store.SaveChangesAsync(cancellationToken);
        if (request.Action is SellerOrderAction.Reject or SellerOrderAction.Cancel)
        {
            await inventory.ReleaseAsync(order.Id, cancellationToken);
        }

        if (refund is not null)
        {
            await money.RefundAsync(order, refund, cancellationToken);
        }

        return OrderMap.Seller(order, now);
    }

    private static Result Capture(Result<RefundDue> result, ref RefundDue? refund)
    {
        if (result.IsFailure)
        {
            return result.Error;
        }

        refund = result.Value;
        return Result.Success();
    }
}

public sealed record GetOrderSettingsQuery : IQuery<OrderSettingsDto>;

internal sealed class GetOrderSettingsHandler(IOrderingStore store, ISellerContext context, ICurrentUser user, ISellerDirectory sellers, IOrderSettlement settlement)
    : IQueryHandler<GetOrderSettingsQuery, OrderSettingsDto>
{
    public async Task<Result<OrderSettingsDto>> Handle(GetOrderSettingsQuery request, CancellationToken cancellationToken)
    {
        var staff = await Staff.CheckAsync(context, user, sellers, Staff.Viewers, cancellationToken);
        if (staff.IsFailure)
        {
            return staff.Error;
        }

        var sellerId = staff.Value.SellerId;
        var s = await store.GetSettingsOfAnyAsync(sellerId, cancellationToken) ?? StoreOrderSettings.Default(sellerId);
        return new OrderSettingsDto(s.MinimumOrderCents, s.AcceptsCashOnDelivery, s.AcceptsCardOnDelivery, s.DefaultPrepMinutes, await settlement.AcceptsOnlineAsync(sellerId, cancellationToken));
    }
}

public sealed record UpdateOrderSettingsCommand(long MinimumOrderCents, bool AcceptsCashOnDelivery, bool AcceptsCardOnDelivery, int DefaultPrepMinutes) : ICommand;

internal sealed class UpdateOrderSettingsHandler(IOrderingStore store, ISellerContext context, ICurrentUser user, ISellerDirectory sellers) : ICommandHandler<UpdateOrderSettingsCommand>
{
    public async Task<Result> Handle(UpdateOrderSettingsCommand request, CancellationToken cancellationToken)
    {
        var staff = await Staff.CheckAsync(context, user, sellers, Staff.Editors, cancellationToken);
        if (staff.IsFailure)
        {
            return staff.Error;
        }

        var sellerId = staff.Value.SellerId;
        var settings = await store.GetSettingsOfAnyAsync(sellerId, cancellationToken);
        if (settings is null)
        {
            settings = StoreOrderSettings.Default(sellerId);
            store.Add(settings);
        }

        var updated = settings.Update(request.MinimumOrderCents, request.AcceptsCashOnDelivery, request.AcceptsCardOnDelivery, request.DefaultPrepMinutes);
        if (updated.IsFailure)
        {
            return updated;
        }

        await store.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

// ---------- Rotina de prazos ----------

/// <summary>
/// Prazos do pedido (rodada a cada 30 s): sem aceite em 8 min → expirado e estornado (CA-ORD-03), N expirações no dia
/// pausam a loja (RN-ORD-06); troca sem resposta em 5 min → remoção (RN-DLV-06); pedido sem pagamento → cancelado.
/// </summary>
public sealed record ProcessOrderTimeoutsCommand : ICommand<TimeoutsResultDto>;

internal sealed class ProcessOrderTimeoutsHandler(
    IOrderingStore store,
    IInventoryService inventory,
    ISellerContextSetter scope,
    IStoreAvailability availability,
    Money money,
    IEventBus bus,
    OrderingOptions options,
    IClock clock,
    ILogger<ProcessOrderTimeoutsHandler> logger)
    : ICommandHandler<ProcessOrderTimeoutsCommand, TimeoutsResultDto>
{
    public async Task<Result<TimeoutsResultDto>> Handle(ProcessOrderTimeoutsCommand request, CancellationToken cancellationToken)
    {
        var now = clock.UtcNow;
        var expired = 0;
        foreach (var order in await store.ListPastAcceptDeadlineAsync(now, cancellationToken))
        {
            var result = order.Expire(now);
            if (result.IsFailure)
            {
                continue;
            }

            scope.SetSeller(order.SellerId);
            bus.Publish(new OrderStatusChangedIntegrationEvent(order.Id, order.SellerId, order.CustomerId, OrderMap.Status(order.Status), order.Number));
            await store.SaveChangesAsync(cancellationToken);
            await inventory.ReleaseAsync(order.Id, cancellationToken);
            await money.RefundAsync(order, result.Value, cancellationToken);
            expired++;

            var today = await store.CountExpiredAsync(order.SellerId, order.LocalDate, cancellationToken);
            if (today > 0 && today % options.ExpirationsToPause == 0)
            {
                await availability.PauseAutomaticallyAsync(order.SellerId, options.AutoPauseMinutes, $"{today} pedidos sem aceite hoje", cancellationToken);
                logger.LogWarning("Loja {SellerId} pausada automaticamente: {Count} pedidos expirados hoje", order.SellerId, today);
            }
        }

        var substitutions = 0;
        foreach (var order in await store.ListWithSubstitutionAsync(cancellationToken))
        {
            var result = order.ExpireSubstitution(now);
            if (result.IsFailure)
            {
                continue;
            }

            scope.SetSeller(order.SellerId);
            await store.SaveChangesAsync(cancellationToken);
            await money.RefundAsync(order, result.Value, cancellationToken);
            substitutions++;
        }

        var unpaid = 0;
        foreach (var order in await store.ListUnpaidSinceAsync(now.AddMinutes(-options.UnpaidMinutes), cancellationToken))
        {
            if (order.CancelUnpaid("Pagamento não concluído", now).IsSuccess)
            {
                scope.SetSeller(order.SellerId);
                await store.SaveChangesAsync(cancellationToken);
                await inventory.ReleaseAsync(order.Id, cancellationToken);
                unpaid++;
            }
        }

        var returnsAutoApproved = 0;
        foreach (var ret in await store.ListReturnsPastReviewDeadlineAsync(now, cancellationToken))
        {
            if (ret.AutoApprove(now, options.ReturnStoreConfirmDays).IsSuccess)
            {
                scope.SetSeller(ret.SellerId);
                await store.SaveChangesAsync(cancellationToken);
                returnsAutoApproved++;
                logger.LogInformation("Devolução {ReturnId} aprovada automaticamente após 48h sem resposta da loja {SellerId}", ret.Id, ret.SellerId);
            }
        }

        var returnsAutoRefunded = 0;
        foreach (var ret in await store.ListReturnsPastConfirmDeadlineAsync(now, cancellationToken))
        {
            var autoRefund = ret.AutoRefundOnTimeout(now);
            if (autoRefund.IsFailure)
            {
                continue;
            }

            scope.SetSeller(ret.SellerId);
            await store.SaveChangesAsync(cancellationToken);
            if (await store.GetOrderOfAnyAsync(ret.OrderId, cancellationToken) is { } retOrder)
            {
                await money.RefundAsync(retOrder, autoRefund.Value, cancellationToken);
            }

            returnsAutoRefunded++;
            logger.LogInformation("Devolução {ReturnId} reembolsada automaticamente após {Days} dias sem confirmação da loja {SellerId}", ret.Id, options.ReturnStoreConfirmDays, ret.SellerId);
        }

        scope.Clear();
        return new TimeoutsResultDto(expired, substitutions, unpaid, returnsAutoApproved, returnsAutoRefunded);
    }
}

// ---------- Contratos para outros módulos ----------

internal sealed class OrderPayments(IOrderingStore store, IInventoryService inventory, ISellerContextSetter scope, IEventBus bus, OrderingOptions options, IClock clock) : IOrderPayments
{
    public async Task<OrderForPayment?> GetAsync(Guid orderId, CancellationToken cancellationToken) =>
        await store.GetOrderOfAnyAsync(orderId, cancellationToken) is { } o
            ? new OrderForPayment(o.Id, o.SellerId, o.CustomerId, o.Number, o.SellerName, o.TotalCents, OrderMap.Method(o.PaymentMethod), OrderMap.Status(o.Status), o.CommissionBps, o.CheckoutId)
            : null;

    public async Task<Result> MarkPaidAsync(Guid orderId, CancellationToken cancellationToken)
    {
        var order = await store.GetOrderOfAnyAsync(orderId, cancellationToken);
        if (order is null)
        {
            return OrderingErrors.OrderNotFound;
        }

        var acceptMinutes = order.IsRetail ? options.MarketAcceptMinutes : options.AcceptMinutes;
        var paid = order.MarkPaid(clock.UtcNow, acceptMinutes);
        if (paid.IsFailure)
        {
            return paid;
        }

        scope.SetSeller(order.SellerId);
        bus.Publish(new OrderStatusChangedIntegrationEvent(order.Id, order.SellerId, order.CustomerId, OrderMap.Status(order.Status), order.Number));
        await store.SaveChangesAsync(cancellationToken);
        await inventory.CommitAsync(order.Id, cancellationToken);
        return Result.Success();
    }

    public async Task CancelUnpaidAsync(Guid orderId, string reason, CancellationToken cancellationToken)
    {
        var order = await store.GetOrderOfAnyAsync(orderId, cancellationToken);
        if (order is not null && order.CancelUnpaid(reason, clock.UtcNow).IsSuccess)
        {
            scope.SetSeller(order.SellerId);
            await store.SaveChangesAsync(cancellationToken);
            await inventory.ReleaseAsync(order.Id, cancellationToken);
        }
    }

    public async Task<CheckoutForPayment?> GetCheckoutAsync(Guid checkoutId, CancellationToken cancellationToken)
    {
        var checkout = await store.GetCheckoutAsync(checkoutId, cancellationToken);
        if (checkout is null)
        {
            return null;
        }

        var orders = await store.ListOrdersByCheckoutAsync(checkoutId, cancellationToken);
        var refs = orders.Select(o => new OrderForPayment(o.Id, o.SellerId, o.CustomerId, o.Number, o.SellerName, o.TotalCents, OrderMap.Method(o.PaymentMethod), OrderMap.Status(o.Status), o.CommissionBps, o.CheckoutId)).ToList();
        return new CheckoutForPayment(checkout.Id, checkout.CustomerId, OrderMap.Method(checkout.PaymentMethod), checkout.TotalCents, refs);
    }

    public async Task<Result> MarkCheckoutPaidAsync(Guid checkoutId, CancellationToken cancellationToken)
    {
        var orders = await store.ListOrdersByCheckoutAsync(checkoutId, cancellationToken);
        if (orders.Count == 0)
        {
            return OrderingErrors.CheckoutNotFound;
        }

        var now = clock.UtcNow;
        foreach (var order in orders)
        {
            var paid = order.MarkPaid(now, options.MarketAcceptMinutes);
            if (paid.IsFailure)
            {
                return paid;
            }

            scope.SetSeller(order.SellerId);
            bus.Publish(new OrderStatusChangedIntegrationEvent(order.Id, order.SellerId, order.CustomerId, OrderMap.Status(order.Status), order.Number));
            await store.SaveChangesAsync(cancellationToken);
            await inventory.CommitAsync(order.Id, cancellationToken);
        }

        scope.Clear();
        return Result.Success();
    }

    public async Task CancelUnpaidCheckoutAsync(Guid checkoutId, string reason, CancellationToken cancellationToken)
    {
        var orders = await store.ListOrdersByCheckoutAsync(checkoutId, cancellationToken);
        var now = clock.UtcNow;
        foreach (var order in orders)
        {
            if (order.CancelUnpaid(reason, now).IsSuccess)
            {
                scope.SetSeller(order.SellerId);
                bus.Publish(new OrderStatusChangedIntegrationEvent(order.Id, order.SellerId, order.CustomerId, OrderMap.Status(order.Status), order.Number));
                await store.SaveChangesAsync(cancellationToken);
                await inventory.ReleaseAsync(order.Id, cancellationToken);
            }
        }

        scope.Clear();
    }
}

internal sealed class OrderDeliveries(IOrderingStore store, ISellerContextSetter scope, Money money, IOrderSettlement settlement, IEventBus bus, IClock clock) : IOrderDeliveries
{
    public async Task<OrderForDelivery?> GetAsync(Guid orderId, CancellationToken cancellationToken) =>
        await store.GetOrderOfAnyAsync(orderId, cancellationToken) is { } o
            ? new OrderForDelivery(
                o.Id, o.SellerId, o.CustomerId, o.Number, OrderMap.Status(o.Status), o.CustomerName, o.CustomerPhone, o.Address.Text, o.Address.Reference,
                o.Address.Latitude, o.Address.Longitude, o.TotalCents, OrderMap.Method(o.PaymentMethod), o.DeliveryCode,
                o.Lines.Select(l => new OrderLineForDelivery(l.Id, l.Name, l.Quantity, l.TotalCents, l.Attributes, l.MinimumAge, l.Removed)).ToList(),
                o.DeliveryFeeCents)
            : null;

    public Task<Result> MarkOutForDeliveryAsync(Guid orderId, Guid courierAccountId, CancellationToken cancellationToken) =>
        ChangeAsync(orderId, o => o.MarkOutForDelivery(courierAccountId, clock.UtcNow), cancellationToken);

    public async Task<Result> MarkDeliveredAsync(Guid orderId, Guid courierAccountId, CancellationToken cancellationToken)
    {
        var done = await ChangeAsync(orderId, o => o.MarkDelivered(courierAccountId, clock.UtcNow), cancellationToken);
        if (done.IsSuccess)
        {
            await settlement.OrderDeliveredAsync(orderId, cancellationToken);
        }

        return done;
    }

    public async Task<Result> RemoveLinesAsync(Guid orderId, IReadOnlyCollection<Guid> lineIds, string reason, Guid courierAccountId, CancellationToken cancellationToken)
    {
        var order = await store.GetOrderOfAnyAsync(orderId, cancellationToken);
        if (order is null)
        {
            return OrderingErrors.OrderNotFound;
        }

        var refunds = new List<RefundDue>();
        foreach (var lineId in lineIds)
        {
            var removed = order.RemoveLine(lineId, courierAccountId, reason, clock.UtcNow);
            if (removed.IsFailure)
            {
                return removed.Error;
            }

            refunds.Add(removed.Value);
        }

        scope.SetSeller(order.SellerId);
        await store.SaveChangesAsync(cancellationToken);
        await money.RefundAsync(order, new RefundDue(refunds.Sum(r => r.AmountCents), reason), cancellationToken);
        return Result.Success();
    }

    public async Task<Result> CancelNoCourierAsync(Guid orderId, Guid byAccountId, string reason, CancellationToken cancellationToken)
    {
        var order = await store.GetOrderOfAnyAsync(orderId, cancellationToken);
        if (order is null)
        {
            return OrderingErrors.OrderNotFound;
        }

        var cancelled = order.CancelByStore(byAccountId, reason, clock.UtcNow);
        if (cancelled.IsFailure)
        {
            return cancelled.Error;
        }

        scope.SetSeller(order.SellerId);
        bus.Publish(new OrderStatusChangedIntegrationEvent(order.Id, order.SellerId, order.CustomerId, OrderMap.Status(order.Status), order.Number));
        await store.SaveChangesAsync(cancellationToken);
        await money.RefundAsync(order, cancelled.Value, cancellationToken);
        return Result.Success();
    }

    private async Task<Result> ChangeAsync(Guid orderId, Func<Order, Result> change, CancellationToken cancellationToken)
    {
        var order = await store.GetOrderOfAnyAsync(orderId, cancellationToken);
        if (order is null)
        {
            return OrderingErrors.OrderNotFound;
        }

        var done = change(order);
        if (done.IsFailure)
        {
            return done;
        }

        scope.SetSeller(order.SellerId);
        bus.Publish(new OrderStatusChangedIntegrationEvent(order.Id, order.SellerId, order.CustomerId, OrderMap.Status(order.Status), order.Number));
        await store.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

internal sealed class OrderReviews(IOrderingStore store) : IOrderReviews
{
    public async Task<OrderForReview?> GetForReviewAsync(Guid orderId, CancellationToken cancellationToken) =>
        await store.GetOrderOfAnyAsync(orderId, cancellationToken) is { } o
            ? new OrderForReview(o.Id, o.SellerId, o.CustomerId, OrderMap.Status(o.Status), o.Status == OrderStatus.Delivered ? o.FinishedAt : null)
            : null;
}

internal sealed class OrderSupport(IOrderingStore store) : IOrderSupport
{
    public async Task<OrderForSupport?> GetForSupportAsync(Guid orderId, CancellationToken cancellationToken) =>
        await store.GetOrderOfAnyAsync(orderId, cancellationToken) is { } o
            ? new OrderForSupport(
                o.Id,
                o.SellerId,
                o.CustomerId,
                o.Number,
                o.SellerName,
                OrderMap.Status(o.Status),
                OrderMap.Method(o.PaymentMethod),
                o.TotalCents,
                o.Status == OrderStatus.Delivered ? o.FinishedAt : null)
            : null;
}
