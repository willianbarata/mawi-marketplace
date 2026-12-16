using Mawi.Market.Application.Abstractions;
using Mawi.Market.Application.Events;
using Mawi.Market.Modules.Catalog.Contracts;
using Mawi.Market.Modules.Ordering.Application;
using Mawi.Market.Modules.Ordering.Contracts;
using Mawi.Market.Modules.Ordering.Domain;
using Mawi.Market.SharedKernel.Results;
using Mawi.Market.SharedKernel.Time;

namespace Mawi.Market.Modules.Ordering.Infrastructure;

/// <summary>Implementação de <see cref="IOrderingPartnerGateway"/> para a API de Parceiros (SPEC-PRT-001).</summary>
internal sealed class OrderingPartnerGateway(
    IOrderingStore store,
    ISellerContextSetter sellerScope,
    IInventoryService inventory,
    Money money,
    IEventBus bus,
    IClock clock) : IOrderingPartnerGateway
{
    public async Task<IReadOnlyList<PartnerOrderSnapshot>> ListOrdersAsync(Guid sellerId, bool activeOnly, int days, CancellationToken cancellationToken)
    {
        sellerScope.SetSeller(sellerId);
        var since = clock.UtcNow.AddDays(-Math.Clamp(days <= 0 ? 30 : days, 1, 90));
        var orders = await store.ListSellerOrdersAsync(activeOnly, since, cancellationToken);
        return orders
            .Where(o => !activeOnly || o.Status != OrderStatus.AwaitingPayment)
            .Select(Map)
            .ToList();
    }

    public async Task<PartnerOrderSnapshot?> GetOrderAsync(Guid sellerId, Guid orderId, CancellationToken cancellationToken)
    {
        sellerScope.SetSeller(sellerId);
        var order = await store.GetSellerOrderAsync(orderId, cancellationToken);
        return order is null ? null : Map(order);
    }

    public async Task<Result<PartnerOrderSnapshot>> AcceptOrderAsync(Guid sellerId, Guid orderId, Guid actorId, int? prepMinutes, CancellationToken cancellationToken)
    {
        sellerScope.SetSeller(sellerId);
        var order = await store.GetSellerOrderAsync(orderId, cancellationToken);
        if (order is null)
        {
            return OrderingErrors.OrderNotFound;
        }

        var settings = await store.GetSettingsOfAnyAsync(sellerId, cancellationToken);
        var prep = prepMinutes ?? settings?.DefaultPrepMinutes ?? StoreOrderSettings.Default(sellerId).DefaultPrepMinutes;
        var res = order.Accept(actorId, prep, clock.UtcNow);
        if (res.IsFailure)
        {
            return res.Error;
        }

        bus.Publish(new OrderStatusChangedIntegrationEvent(order.Id, order.SellerId, order.CustomerId, OrderMap.Status(order.Status), order.Number));
        await store.SaveChangesAsync(cancellationToken);
        return Map(order);
    }

    public async Task<Result<PartnerOrderSnapshot>> RejectOrderAsync(Guid sellerId, Guid orderId, Guid actorId, string reason, CancellationToken cancellationToken)
    {
        sellerScope.SetSeller(sellerId);
        var order = await store.GetSellerOrderAsync(orderId, cancellationToken);
        if (order is null)
        {
            return OrderingErrors.OrderNotFound;
        }

        var res = order.Reject(actorId, reason, clock.UtcNow);
        if (res.IsFailure)
        {
            return res.Error;
        }

        bus.Publish(new OrderStatusChangedIntegrationEvent(order.Id, order.SellerId, order.CustomerId, OrderMap.Status(order.Status), order.Number));
        await store.SaveChangesAsync(cancellationToken);
        await inventory.ReleaseAsync(order.Id, cancellationToken);
        await money.RefundAsync(order, res.Value, cancellationToken);
        return Map(order);
    }

    public async Task<Result<PartnerOrderSnapshot>> AdvanceStatusAsync(Guid sellerId, Guid orderId, Guid actorId, string targetStatus, string? pickupCode, CancellationToken cancellationToken)
    {
        sellerScope.SetSeller(sellerId);
        var order = await store.GetSellerOrderAsync(orderId, cancellationToken);
        if (order is null)
        {
            return OrderingErrors.OrderNotFound;
        }

        var now = clock.UtcNow;
        Result res = (targetStatus ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            OrderStatuses.Preparing => order.StartPreparing(actorId, now),
            OrderStatuses.Ready => order.MarkReady(actorId, now),
            OrderStatuses.OutForDelivery => order.MarkOutForDelivery(actorId, now),
            OrderStatuses.Delivered when order.FulfillmentMode == FulfillmentMode.Pickup => order.ConfirmPickup(pickupCode ?? string.Empty, actorId, now),
            _ => Error.Validation("ordering.invalid_target_status", "Status de destino inválido para a API de Parceiros."),
        };

        if (res.IsFailure)
        {
            return res.Error;
        }

        bus.Publish(new OrderStatusChangedIntegrationEvent(order.Id, order.SellerId, order.CustomerId, OrderMap.Status(order.Status), order.Number));
        await store.SaveChangesAsync(cancellationToken);
        return Map(order);
    }

    public async Task<Result<PartnerOrderSnapshot>> SetFiscalKeyAsync(Guid sellerId, Guid orderId, Guid actorId, string fiscalKey, CancellationToken cancellationToken)
    {
        sellerScope.SetSeller(sellerId);
        var order = await store.GetSellerOrderAsync(orderId, cancellationToken);
        if (order is null)
        {
            return OrderingErrors.OrderNotFound;
        }

        var res = order.SetFiscalKey(fiscalKey, actorId, clock.UtcNow);
        if (res.IsFailure)
        {
            return res.Error;
        }

        await store.SaveChangesAsync(cancellationToken);
        return Map(order);
    }

    private static PartnerOrderSnapshot Map(Order o) => new(
        o.Id,
        o.SellerId,
        o.Number,
        OrderMap.Status(o.Status),
        OrderMap.Method(o.PaymentMethod),
        OrderMap.Fulfillment(o.FulfillmentMode),
        o.SubtotalCents,
        o.DeliveryFeeCents,
        o.TotalCents,
        o.CustomerName,
        o.Address.Text,
        o.Notes,
        o.FiscalKey,
        o.PlacedAt,
        o.AcceptDeadline,
        o.PromisedAt,
        o.PrepMinutes,
        o.Lines.Select(l => new PartnerOrderLineSnapshot(l.Id, l.VariantId, l.Name, l.Quantity, l.UnitPriceCents, l.TotalCents, l.Notes, l.Removed)).ToList());
}
