using Mawi.Market.Application.Abstractions;
using Mawi.Market.Application.Events;
using Mawi.Market.Application.Messaging;
using Mawi.Market.Modules.Delivery.Contracts;
using Mawi.Market.Modules.Identity.Contracts;
using Mawi.Market.Modules.Notifications.Contracts;
using Mawi.Market.Modules.Notifications.Domain;
using Mawi.Market.Modules.Ordering.Contracts;
using Mawi.Market.Modules.Sellers.Contracts;
using Mawi.Market.SharedKernel.Results;
using Mawi.Market.SharedKernel.Time;

namespace Mawi.Market.Modules.Notifications.Application;

public sealed class NotificationsOptions
{
    public const string Section = "Notifications";

    /// <summary>"simulated" (dev/testes) ou "expo" (Expo Push Service).</summary>
    public string PushProvider { get; set; } = "simulated";

    public string ExpoAccessToken { get; set; } = string.Empty;
}

public interface INotificationsStore
{
    Task<DeviceToken?> FindTokenAsync(Guid accountId, string deviceId, CancellationToken cancellationToken);

    Task<IReadOnlyList<DeviceToken>> ListTokensForAccountsAsync(IReadOnlyCollection<Guid> accountIds, CancellationToken cancellationToken);

    Task DeleteTokenAsync(Guid accountId, string deviceId, CancellationToken cancellationToken);

    Task DeleteAllForAccountAsync(Guid accountId, CancellationToken cancellationToken);

    Task DeleteByTokenValuesAsync(IReadOnlyCollection<string> tokens, CancellationToken cancellationToken);

    Task<IReadOnlyList<NotificationPreference>> ListPreferencesAsync(Guid accountId, CancellationToken cancellationToken);

    Task<bool> IsEnabledAsync(Guid accountId, string type, CancellationToken cancellationToken);

    void Add(DeviceToken token);

    void Add(NotificationPreference preference);

    Task SaveChangesAsync(CancellationToken cancellationToken);
}

public sealed record PushMessage(
    IReadOnlyList<string> Tokens,
    string Title,
    string Body,
    string Priority,
    string? Sound,
    IReadOnlyDictionary<string, string>? Data = null);

public sealed record PushSendResult(int Sent, int Failed, IReadOnlyList<string> UnregisteredTokens);

public interface IPushSender
{
    Task<PushSendResult> SendAsync(PushMessage message, CancellationToken cancellationToken);
}

public sealed record NotificationPreferenceDto(string Type, bool Enabled, bool CanDisable);

public sealed record NotificationPreferenceInput(string Type, bool Enabled);

// ---------- Comandos e consultas do usuário ----------

public sealed record RegisterDeviceTokenCommand(string DeviceId, string Platform, string Token) : ICommand;

internal sealed class RegisterDeviceTokenHandler(INotificationsStore store, ICurrentUser user, IClock clock)
    : ICommandHandler<RegisterDeviceTokenCommand>
{
    public async Task<Result> Handle(RegisterDeviceTokenCommand request, CancellationToken cancellationToken)
    {
        var accountId = user.UserId!.Value;
        var now = clock.UtcNow;
        var cleanDevice = request.DeviceId?.Trim() ?? string.Empty;
        var existing = await store.FindTokenAsync(accountId, cleanDevice, cancellationToken);
        if (existing is not null)
        {
            var refreshed = existing.Refresh(request.Platform, request.Token, now);
            if (refreshed.IsFailure)
            {
                return refreshed;
            }
        }
        else
        {
            var created = DeviceToken.Register(accountId, cleanDevice, request.Platform, request.Token, now);
            if (created.IsFailure)
            {
                return created.Error;
            }

            store.Add(created.Value);
        }

        await store.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

public sealed record RemoveDeviceTokenCommand(string DeviceId) : ICommand;

internal sealed class RemoveDeviceTokenHandler(INotificationsStore store, ICurrentUser user)
    : ICommandHandler<RemoveDeviceTokenCommand>
{
    public async Task<Result> Handle(RemoveDeviceTokenCommand request, CancellationToken cancellationToken)
    {
        var cleanDevice = request.DeviceId?.Trim() ?? string.Empty;
        if (cleanDevice.Length > 0)
        {
            await store.DeleteTokenAsync(user.UserId!.Value, cleanDevice, cancellationToken);
        }

        return Result.Success();
    }
}

public sealed record GetNotificationPreferencesQuery : IQuery<IReadOnlyList<NotificationPreferenceDto>>;

internal sealed class GetNotificationPreferencesHandler(INotificationsStore store, ICurrentUser user)
    : IQueryHandler<GetNotificationPreferencesQuery, IReadOnlyList<NotificationPreferenceDto>>
{
    public async Task<Result<IReadOnlyList<NotificationPreferenceDto>>> Handle(GetNotificationPreferencesQuery request, CancellationToken cancellationToken)
    {
        var saved = (await store.ListPreferencesAsync(user.UserId!.Value, cancellationToken))
            .ToDictionary(p => p.Type, p => p.Enabled, StringComparer.Ordinal);
        return NotificationTypes.All
            .Select(type => new NotificationPreferenceDto(type, !NotificationTypes.CanDisable(type) || saved.GetValueOrDefault(type, true), NotificationTypes.CanDisable(type)))
            .ToList();
    }
}

public sealed record UpdateNotificationPreferencesCommand(IReadOnlyList<NotificationPreferenceInput> Preferences)
    : ICommand<IReadOnlyList<NotificationPreferenceDto>>;

internal sealed class UpdateNotificationPreferencesHandler(INotificationsStore store, ICurrentUser user)
    : ICommandHandler<UpdateNotificationPreferencesCommand, IReadOnlyList<NotificationPreferenceDto>>
{
    public async Task<Result<IReadOnlyList<NotificationPreferenceDto>>> Handle(UpdateNotificationPreferencesCommand request, CancellationToken cancellationToken)
    {
        if (request.Preferences is null)
        {
            return NotificationErrors.InvalidType;
        }

        foreach (var item in request.Preferences)
        {
            if (!NotificationTypes.All.Contains(item.Type))
            {
                return NotificationErrors.InvalidType;
            }

            if (!item.Enabled && !NotificationTypes.CanDisable(item.Type))
            {
                return NotificationErrors.CannotDisableOrderPlaced;
            }
        }

        var accountId = user.UserId!.Value;
        var existing = (await store.ListPreferencesAsync(accountId, cancellationToken))
            .ToDictionary(p => p.Type, StringComparer.Ordinal);
        foreach (var item in request.Preferences)
        {
            if (existing.TryGetValue(item.Type, out var pref))
            {
                pref.SetEnabled(item.Enabled);
            }
            else
            {
                var created = NotificationPreference.Create(accountId, item.Type, item.Enabled);
                store.Add(created);
                existing[item.Type] = created;
            }
        }

        await store.SaveChangesAsync(cancellationToken);
        return NotificationTypes.All
            .Select(type => new NotificationPreferenceDto(type, !NotificationTypes.CanDisable(type) || (existing.TryGetValue(type, out var p) ? p.Enabled : true), NotificationTypes.CanDisable(type)))
            .ToList();
    }
}

// ---------- Despacho de eventos em tempo real e push ----------

internal sealed class NotificationDispatcher(INotificationsStore store, ISellerDirectory sellers, IPushSender push) : IAccountPushNotifier
{
    private static readonly string[] FrontRoles = [SellerRoleNames.Owner, SellerRoleNames.Manager, SellerRoleNames.Attendant];

    public async Task NotifyNewStoreOrderAsync(Guid storeId, Guid orderId, int number, CancellationToken cancellationToken)
    {
        var accounts = new HashSet<Guid>();
        foreach (var role in FrontRoles)
        {
            foreach (var id in await sellers.MembersWithRoleAsync(storeId, role, cancellationToken))
            {
                accounts.Add(id);
            }
        }

        if (accounts.Count == 0)
        {
            return;
        }

        var tokens = (await store.ListTokensForAccountsAsync(accounts, cancellationToken))
            .Select(t => t.Token)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        if (tokens.Count == 0)
        {
            return;
        }

        // RN-RT-05 / CA-RT-04: pedido novo sempre tem alta prioridade e som "pedido_novo".
        var result = await push.SendAsync(
            new PushMessage(
                tokens,
                "Novo pedido",
                $"Pedido #{number} aguardando aceite.",
                Priority: "high",
                Sound: "pedido_novo",
                Data: new Dictionary<string, string>
                {
                    ["type"] = NotificationTypes.OrderPlaced,
                    ["orderId"] = orderId.ToString(),
                    ["storeId"] = storeId.ToString(),
                    ["number"] = number.ToString(System.Globalization.CultureInfo.InvariantCulture),
                }),
            cancellationToken);

        await CleanupUnregisteredAsync(result, cancellationToken);
    }

    public async Task NotifyAccountAsync(
        Guid accountId,
        string type,
        string title,
        string body,
        IReadOnlyDictionary<string, string> data,
        CancellationToken cancellationToken)
    {
        if (NotificationTypes.CanDisable(type) && !await store.IsEnabledAsync(accountId, type, cancellationToken))
        {
            return;
        }

        var tokens = (await store.ListTokensForAccountsAsync([accountId], cancellationToken))
            .Select(t => t.Token)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        if (tokens.Count == 0)
        {
            return;
        }

        var result = await push.SendAsync(
            new PushMessage(tokens, title, body, Priority: "default", Sound: "default", Data: data),
            cancellationToken);

        await CleanupUnregisteredAsync(result, cancellationToken);
    }

    private async Task CleanupUnregisteredAsync(PushSendResult result, CancellationToken cancellationToken)
    {
        if (result.UnregisteredTokens.Count > 0)
        {
            // RN-RT-07: apaga tokens que o provedor marcou como não registrados.
            await store.DeleteByTokenValuesAsync(result.UnregisteredTokens, cancellationToken);
        }
    }
}

/// <summary>Pedido criado: se pagamento na entrega, já entra na fila da loja; senão, só notifica o consumidor.</summary>
internal sealed class OrderPlacedNotificationHandler(IRealtimePublisher realtime, NotificationDispatcher dispatcher)
    : IIntegrationEventHandler<OrderPlacedIntegrationEvent>
{
    public async Task Handle(OrderPlacedIntegrationEvent e, CancellationToken cancellationToken)
    {
        var isOnDelivery = e.PaymentMethod is PaymentMethodNames.CashOnDelivery or PaymentMethodNames.CardOnDelivery;
        var status = isOnDelivery ? OrderStatuses.AwaitingAcceptance : OrderStatuses.AwaitingPayment;
        var payload = new { orderId = e.OrderId, number = e.Number, status, at = e.OccurredAt };

        await realtime.PublishAsync(RealtimeGroups.Order(e.OrderId), RealtimeEvents.OrderStatusChanged, payload, e.OccurredAt, cancellationToken);

        if (isOnDelivery)
        {
            await realtime.PublishAsync(RealtimeGroups.Seller(e.StoreId), RealtimeEvents.OrderPlaced, payload, e.OccurredAt, cancellationToken);
            await dispatcher.NotifyNewStoreOrderAsync(e.StoreId, e.OrderId, e.Number, cancellationToken);
        }
    }
}

/// <summary>Mudança de status do pedido: atualiza loja e consumidor sem dados pessoais (RN-RT-02, CA-RT-03).</summary>
internal sealed class OrderStatusChangedNotificationHandler(IRealtimePublisher realtime, NotificationDispatcher dispatcher)
    : IIntegrationEventHandler<OrderStatusChangedIntegrationEvent>
{
    public async Task Handle(OrderStatusChangedIntegrationEvent e, CancellationToken cancellationToken)
    {
        var payload = new { orderId = e.OrderId, number = e.Number, status = e.Status, at = e.OccurredAt };

        await realtime.PublishAsync(RealtimeGroups.Order(e.OrderId), RealtimeEvents.OrderStatusChanged, payload, e.OccurredAt, cancellationToken);
        await realtime.PublishAsync(RealtimeGroups.Seller(e.StoreId), RealtimeEvents.OrderStatusChanged, payload, e.OccurredAt, cancellationToken);

        if (e.Status == OrderStatuses.AwaitingAcceptance)
        {
            await realtime.PublishAsync(RealtimeGroups.Seller(e.StoreId), RealtimeEvents.OrderPlaced, payload, e.OccurredAt, cancellationToken);
            await dispatcher.NotifyNewStoreOrderAsync(e.StoreId, e.OrderId, e.Number, cancellationToken);
            return;
        }

        var (type, title, body) = e.Status switch
        {
            OrderStatuses.Accepted => (NotificationTypes.OrderAccepted, "Pedido aceito", $"Seu pedido #{e.Number} foi aceito pela loja."),
            OrderStatuses.Rejected or OrderStatuses.Expired => (NotificationTypes.OrderRejected, "Pedido não confirmado", $"Seu pedido #{e.Number} não pôde ser confirmado."),
            OrderStatuses.OutForDelivery => (NotificationTypes.OrderOutForDelivery, "Pedido saiu para entrega", $"Seu pedido #{e.Number} está a caminho."),
            OrderStatuses.Delivered => (NotificationTypes.OrderDelivered, "Pedido entregue", $"Seu pedido #{e.Number} foi entregue."),
            _ => (null, null, null),
        };

        if (type is not null)
        {
            await dispatcher.NotifyAccountAsync(
                e.CustomerId,
                type,
                title!,
                body!,
                new Dictionary<string, string>
                {
                    ["type"] = type,
                    ["orderId"] = e.OrderId.ToString(),
                    ["status"] = e.Status,
                },
                cancellationToken);
        }
    }
}

internal sealed class SubstitutionProposedNotificationHandler(IRealtimePublisher realtime, NotificationDispatcher dispatcher)
    : IIntegrationEventHandler<SubstitutionProposedIntegrationEvent>
{
    public async Task Handle(SubstitutionProposedIntegrationEvent e, CancellationToken cancellationToken)
    {
        var payload = new { orderId = e.OrderId, number = e.Number, lineId = e.LineId, expiresAt = e.ExpiresAt, at = e.OccurredAt };
        await realtime.PublishAsync(RealtimeGroups.Order(e.OrderId), RealtimeEvents.SubstitutionProposed, payload, e.OccurredAt, cancellationToken);
        await dispatcher.NotifyAccountAsync(
            e.CustomerId,
            NotificationTypes.SubstitutionProposed,
            "Troca de item sugerida",
            $"A loja sugeriu uma troca no pedido #{e.Number}.",
            new Dictionary<string, string>
            {
                ["type"] = NotificationTypes.SubstitutionProposed,
                ["orderId"] = e.OrderId.ToString(),
            },
            cancellationToken);
    }
}

internal sealed class CourierAssignedNotificationHandler(IRealtimePublisher realtime, NotificationDispatcher dispatcher)
    : IIntegrationEventHandler<CourierAssignedIntegrationEvent>
{
    public async Task Handle(CourierAssignedIntegrationEvent e, CancellationToken cancellationToken)
    {
        var payload = new { deliveryId = e.DeliveryId, orderId = e.OrderId, number = e.OrderNumber, at = e.OccurredAt };
        await realtime.PublishAsync(RealtimeGroups.Courier(e.CourierAccountId), RealtimeEvents.CourierAssigned, payload, e.OccurredAt, cancellationToken);
        await realtime.PublishAsync(RealtimeGroups.Seller(e.StoreId), RealtimeEvents.CourierAssigned, payload, e.OccurredAt, cancellationToken);
        await dispatcher.NotifyAccountAsync(
            e.CourierAccountId,
            NotificationTypes.CourierAssigned,
            "Nova entrega atribuída",
            $"Pedido #{e.OrderNumber} atribuído para você.",
            new Dictionary<string, string>
            {
                ["type"] = NotificationTypes.CourierAssigned,
                ["deliveryId"] = e.DeliveryId.ToString(),
                ["orderId"] = e.OrderId.ToString(),
            },
            cancellationToken);
    }
}

internal sealed class DeliveryStartedNotificationHandler(IRealtimePublisher realtime)
    : IIntegrationEventHandler<DeliveryStartedIntegrationEvent>
{
    public async Task Handle(DeliveryStartedIntegrationEvent e, CancellationToken cancellationToken)
    {
        var payload = new { deliveryId = e.DeliveryId, orderId = e.OrderId, status = "on_the_way", at = e.OccurredAt };
        await realtime.PublishAsync(RealtimeGroups.Courier(e.CourierAccountId), RealtimeEvents.DeliveryStatusChanged, payload, e.OccurredAt, cancellationToken);
        await realtime.PublishAsync(RealtimeGroups.Seller(e.StoreId), RealtimeEvents.DeliveryStatusChanged, payload, e.OccurredAt, cancellationToken);
    }
}

internal sealed class DeliveryCompletedNotificationHandler(IRealtimePublisher realtime)
    : IIntegrationEventHandler<DeliveryCompletedIntegrationEvent>
{
    public async Task Handle(DeliveryCompletedIntegrationEvent e, CancellationToken cancellationToken)
    {
        realtime.ClearPositionThrottle(e.OrderId);
        var payload = new { deliveryId = e.DeliveryId, orderId = e.OrderId, status = "delivered", at = e.OccurredAt };
        await realtime.PublishAsync(RealtimeGroups.Seller(e.StoreId), RealtimeEvents.DeliveryStatusChanged, payload, e.OccurredAt, cancellationToken);
    }
}

/// <summary>RN-RT-07 / CA-RT-05: apaga o token de push quando o aparelho faz logout ou é revogado.</summary>
internal sealed class SessionRevokedNotificationHandler(INotificationsStore store)
    : IIntegrationEventHandler<SessionRevokedIntegrationEvent>
{
    public Task Handle(SessionRevokedIntegrationEvent e, CancellationToken cancellationToken) =>
        store.DeleteTokenAsync(e.AccountId, e.DeviceId, cancellationToken);
}

internal sealed class AccountRemovedNotificationHandler(INotificationsStore store)
    : IIntegrationEventHandler<AccountDeletedIntegrationEvent>,
      IIntegrationEventHandler<AccountBlockedIntegrationEvent>
{
    public Task Handle(AccountDeletedIntegrationEvent e, CancellationToken cancellationToken) =>
        store.DeleteAllForAccountAsync(e.AccountId, cancellationToken);

    public Task Handle(AccountBlockedIntegrationEvent e, CancellationToken cancellationToken) =>
        store.DeleteAllForAccountAsync(e.AccountId, cancellationToken);
}
