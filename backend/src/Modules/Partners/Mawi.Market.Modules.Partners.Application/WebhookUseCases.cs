using System.Text.Json;
using Mawi.Market.Application.Abstractions;
using Mawi.Market.Application.Events;
using Mawi.Market.Application.Messaging;
using Mawi.Market.Modules.Delivery.Contracts;
using Mawi.Market.Modules.Finance.Contracts;
using Mawi.Market.Modules.Ordering.Contracts;
using Mawi.Market.Modules.Partners.Contracts;
using Mawi.Market.Modules.Partners.Domain;
using Mawi.Market.Modules.Sellers.Contracts;
using Mawi.Market.SharedKernel.Results;
using Mawi.Market.SharedKernel.Time;
using Microsoft.Extensions.Logging;

namespace Mawi.Market.Modules.Partners.Application;

// ---------- Enfileiramento de webhooks a partir dos eventos do Outbox ----------

internal sealed class WebhookEnqueuer(IPartnersStore store, ISellerContextSetter sellerScope, IClock clock)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task EnqueueAsync(
        Guid sellerId,
        string eventType,
        Guid eventId,
        Guid? referenceOrderId,
        string[] requiredAnyScope,
        object data,
        CancellationToken cancellationToken)
    {
        var active = await store.ListActiveConnectionsForSellerAsync(sellerId, cancellationToken);
        if (active.Count == 0)
        {
            return;
        }

        var now = clock.UtcNow;
        var envelope = new
        {
            id = eventId,
            @event = eventType,
            sellerId,
            occurredAt = now,
            data,
        };
        var payloadJson = JsonSerializer.Serialize(envelope, JsonOptions);

        var added = 0;
        sellerScope.SetSeller(sellerId);
        foreach (var (connection, app) in active)
        {
            if (!app.Active || string.IsNullOrWhiteSpace(app.WebhookUrl))
            {
                continue;
            }

            if (requiredAnyScope.Length > 0 && !requiredAnyScope.Any(connection.HasScope))
            {
                continue;
            }

            store.Add(WebhookDelivery.Enqueue(connection, eventType, eventId, referenceOrderId, app.WebhookUrl, payloadJson, now));
            added++;
        }

        if (added > 0)
        {
            await store.SaveChangesAsync(cancellationToken);
        }
    }
}

internal sealed class WebhookOnOrderPlacedHandler(WebhookEnqueuer enqueuer)
    : IIntegrationEventHandler<OrderPlacedIntegrationEvent>
{
    public Task Handle(OrderPlacedIntegrationEvent e, CancellationToken cancellationToken) =>
        enqueuer.EnqueueAsync(
            e.StoreId,
            "order.created",
            e.EventId,
            e.OrderId,
            [PartnerScopeNames.OrdersRead, PartnerScopeNames.OrdersWrite],
            new { e.OrderId, e.Number, e.TotalCents, e.PaymentMethod },
            cancellationToken);
}

internal sealed class WebhookOnOrderStatusChangedHandler(WebhookEnqueuer enqueuer)
    : IIntegrationEventHandler<OrderStatusChangedIntegrationEvent>
{
    public async Task Handle(OrderStatusChangedIntegrationEvent e, CancellationToken cancellationToken)
    {
        await enqueuer.EnqueueAsync(
            e.StoreId,
            "order.status_changed",
            e.EventId,
            e.OrderId,
            [PartnerScopeNames.OrdersRead, PartnerScopeNames.OrdersWrite],
            new { e.OrderId, e.Number, e.Status },
            cancellationToken);

        if (e.Status is OrderStatuses.Cancelled or OrderStatuses.Rejected or OrderStatuses.Expired)
        {
            await enqueuer.EnqueueAsync(
                e.StoreId,
                "order.cancelled",
                Guid.CreateVersion7(),
                e.OrderId,
                [PartnerScopeNames.OrdersRead, PartnerScopeNames.OrdersWrite],
                new { e.OrderId, e.Number, reason = e.Status },
                cancellationToken);
        }
    }
}

internal sealed class WebhookOnCourierAssignedHandler(WebhookEnqueuer enqueuer)
    : IIntegrationEventHandler<CourierAssignedIntegrationEvent>
{
    public Task Handle(CourierAssignedIntegrationEvent e, CancellationToken cancellationToken) =>
        enqueuer.EnqueueAsync(
            e.StoreId,
            "delivery.courier_assigned",
            e.EventId,
            e.OrderId,
            [PartnerScopeNames.OrdersRead, PartnerScopeNames.OrdersWrite],
            new { e.DeliveryId, e.OrderId, e.OrderNumber },
            cancellationToken);
}

internal sealed class WebhookOnDeliveryStartedHandler(WebhookEnqueuer enqueuer)
    : IIntegrationEventHandler<DeliveryStartedIntegrationEvent>
{
    public Task Handle(DeliveryStartedIntegrationEvent e, CancellationToken cancellationToken) =>
        enqueuer.EnqueueAsync(
            e.StoreId,
            "delivery.picked_up",
            e.EventId,
            e.OrderId,
            [PartnerScopeNames.OrdersRead, PartnerScopeNames.OrdersWrite],
            new { e.DeliveryId, e.OrderId },
            cancellationToken);
}

internal sealed class WebhookOnDeliveryCompletedHandler(WebhookEnqueuer enqueuer)
    : IIntegrationEventHandler<DeliveryCompletedIntegrationEvent>
{
    public Task Handle(DeliveryCompletedIntegrationEvent e, CancellationToken cancellationToken) =>
        enqueuer.EnqueueAsync(
            e.StoreId,
            "delivery.delivered",
            e.EventId,
            e.OrderId,
            [PartnerScopeNames.OrdersRead, PartnerScopeNames.OrdersWrite],
            new { e.DeliveryId, e.OrderId, e.WithCode },
            cancellationToken);
}

internal sealed class WebhookOnReturnRequestedHandler(WebhookEnqueuer enqueuer)
    : IIntegrationEventHandler<ReturnRequestedIntegrationEvent>
{
    public Task Handle(ReturnRequestedIntegrationEvent e, CancellationToken cancellationToken) =>
        enqueuer.EnqueueAsync(
            e.StoreId,
            "return.requested",
            e.EventId,
            e.OrderId,
            [PartnerScopeNames.OrdersRead, PartnerScopeNames.OrdersWrite],
            new { e.ReturnId, e.OrderId, e.OrderNumber, e.Reason, e.RefundAmountCents },
            cancellationToken);
}

internal sealed class WebhookOnStorePausedHandler(WebhookEnqueuer enqueuer)
    : IIntegrationEventHandler<StorePausedIntegrationEvent>
{
    public Task Handle(StorePausedIntegrationEvent e, CancellationToken cancellationToken) =>
        enqueuer.EnqueueAsync(
            e.StoreId,
            "store.paused",
            e.EventId,
            null,
            [PartnerScopeNames.OrdersRead, PartnerScopeNames.OrdersWrite, PartnerScopeNames.StoreWrite],
            new { e.Reason, e.Until, e.Automatic },
            cancellationToken);
}

internal sealed class WebhookOnPayoutPaidHandler(WebhookEnqueuer enqueuer)
    : IIntegrationEventHandler<PayoutPaidIntegrationEvent>
{
    public Task Handle(PayoutPaidIntegrationEvent e, CancellationToken cancellationToken) =>
        enqueuer.EnqueueAsync(
            e.StoreId,
            "payout.paid",
            e.EventId,
            null,
            [PartnerScopeNames.FinanceRead],
            new { e.PayoutId, e.AmountCents, e.PaidAt },
            cancellationToken);
}

// ---------- Despacho, painel e reenvio manual de webhooks ----------

public sealed record ProcessPendingWebhooksCommand(int BatchSize = 50) : ICommand<WebhookDispatchSummaryDto>;

internal sealed class ProcessPendingWebhooksHandler(
    IPartnersStore store,
    ISellerContextSetter sellerScope,
    IWebhookSender sender,
    IClock clock,
    ILogger<ProcessPendingWebhooksHandler> logger)
    : ICommandHandler<ProcessPendingWebhooksCommand, WebhookDispatchSummaryDto>
{
    public async Task<Result<WebhookDispatchSummaryDto>> Handle(ProcessPendingWebhooksCommand request, CancellationToken cancellationToken)
    {
        var now = clock.UtcNow;
        var due = await store.ListPendingWebhooksDueAsync(now, Math.Clamp(request.BatchSize, 1, 200), cancellationToken);
        if (due.Count == 0)
        {
            return new WebhookDispatchSummaryDto(0, 0, 0);
        }

        var apps = (await store.ListApplicationsAsync(cancellationToken)).ToDictionary(a => a.Id);
        var delivered = 0;
        var failed = 0;

        foreach (var delivery in due)
        {
            sellerScope.SetSeller(delivery.SellerId);
            if (!apps.TryGetValue(delivery.ApplicationId, out var app) || !app.Active || string.IsNullOrWhiteSpace(app.WebhookUrl))
            {
                delivery.Cancel();
                await store.SaveChangesAsync(cancellationToken);
                continue;
            }

            var sendTime = clock.UtcNow;
            var ts = sendTime.ToUnixTimeSeconds();
            var signature = PartnerCrypto.SignWebhook(app.WebhookSecret, ts, delivery.PayloadJson);

            var result = await sender.SendAsync(
                delivery.TargetUrl,
                delivery.EventType,
                delivery.Id,
                ts,
                signature,
                delivery.PayloadJson,
                cancellationToken);

            if (result.Succeeded)
            {
                delivery.RecordSuccess(result.HttpStatus ?? 200, result.DurationMs, result.ResponseSnippet, clock.UtcNow);
                delivered++;
                logger.LogInformation("Webhook entregue: {DeliveryId} ({Event}) -> {Status} em {Ms} ms", delivery.Id, delivery.EventType, result.HttpStatus, result.DurationMs);
            }
            else
            {
                delivery.RecordFailure(result.HttpStatus, result.DurationMs, result.ResponseSnippet, result.ErrorMessage, clock.UtcNow);
                failed++;
                logger.LogWarning("Falha no webhook {DeliveryId} ({Event}, tentativa {Attempt}): {Error}", delivery.Id, delivery.EventType, delivery.AttemptCount, delivery.LastError);
            }

            await store.SaveChangesAsync(cancellationToken);
        }

        return new WebhookDispatchSummaryDto(due.Count, delivered, failed);
    }
}

public sealed record ListSellerWebhookDeliveriesQuery(int Take = 50) : IQuery<IReadOnlyList<WebhookDeliveryDto>>;

internal sealed class ListSellerWebhookDeliveriesHandler(IPartnersStore store)
    : IQueryHandler<ListSellerWebhookDeliveriesQuery, IReadOnlyList<WebhookDeliveryDto>>
{
    public async Task<Result<IReadOnlyList<WebhookDeliveryDto>>> Handle(ListSellerWebhookDeliveriesQuery request, CancellationToken cancellationToken)
    {
        var list = await store.ListSellerWebhookDeliveriesAsync(Math.Clamp(request.Take, 1, 100), cancellationToken);
        var apps = (await store.ListApplicationsAsync(cancellationToken)).ToDictionary(a => a.Id, a => a.Name);
        return list.Select(d => PartnerMap.Delivery(d, apps.GetValueOrDefault(d.ApplicationId, d.ApplicationId.ToString()))).ToList();
    }
}

public sealed record ListAdminWebhookDeliveriesQuery(Guid? SellerId, Guid? ApplicationId, int Take = 50) : IQuery<IReadOnlyList<WebhookDeliveryDto>>;

internal sealed class ListAdminWebhookDeliveriesHandler(IPartnersStore store)
    : IQueryHandler<ListAdminWebhookDeliveriesQuery, IReadOnlyList<WebhookDeliveryDto>>
{
    public async Task<Result<IReadOnlyList<WebhookDeliveryDto>>> Handle(ListAdminWebhookDeliveriesQuery request, CancellationToken cancellationToken)
    {
        var list = await store.ListAdminWebhookDeliveriesAsync(request.SellerId, request.ApplicationId, Math.Clamp(request.Take, 1, 100), cancellationToken);
        var apps = (await store.ListApplicationsAsync(cancellationToken)).ToDictionary(a => a.Id, a => a.Name);
        return list.Select(d => PartnerMap.Delivery(d, apps.GetValueOrDefault(d.ApplicationId, d.ApplicationId.ToString()))).ToList();
    }
}

public sealed record RetrySellerWebhookCommand(Guid DeliveryId) : ICommand<WebhookDeliveryDto>;

internal sealed class RetrySellerWebhookHandler(
    IPartnersStore store,
    ISellerContext sellerContext,
    ICurrentUser user,
    ISellerDirectory sellers,
    IClock clock)
    : ICommandHandler<RetrySellerWebhookCommand, WebhookDeliveryDto>
{
    public async Task<Result<WebhookDeliveryDto>> Handle(RetrySellerWebhookCommand request, CancellationToken cancellationToken)
    {
        var sellerId = sellerContext.RequireSellerId();
        if (user.UserId is not { } accountId || !await sellers.CanEditStoreAsync(sellerId, accountId, cancellationToken))
        {
            return PartnersErrors.RoleForbidden;
        }

        var delivery = await store.GetSellerWebhookDeliveryAsync(request.DeliveryId, cancellationToken);
        if (delivery is null)
        {
            return PartnersErrors.DeliveryNotFound;
        }

        var res = delivery.ScheduleManualRetry(clock.UtcNow);
        if (res.IsFailure)
        {
            return res.Error;
        }

        await store.SaveChangesAsync(cancellationToken);
        var app = await store.GetApplicationAsync(delivery.ApplicationId, cancellationToken);
        return PartnerMap.Delivery(delivery, app?.Name ?? delivery.ApplicationId.ToString());
    }
}
