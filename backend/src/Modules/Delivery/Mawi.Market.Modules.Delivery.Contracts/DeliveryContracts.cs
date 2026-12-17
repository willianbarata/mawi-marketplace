using Mawi.Market.SharedKernel.Events;

namespace Mawi.Market.Modules.Delivery.Contracts;

public static class DeliveryModuleInfo
{
    public const string Code = "delivery";
    public const string Schema = "delivery";
}

public static class DeliveryPermissions
{
    public const string Manage = "delivery.manage";
}

public sealed record CourierAssignedIntegrationEvent(Guid DeliveryId, Guid OrderId, Guid StoreId, Guid CourierAccountId, int OrderNumber) : IntegrationEvent(StoreId);

public sealed record DeliveryStartedIntegrationEvent(Guid DeliveryId, Guid OrderId, Guid StoreId, Guid CourierAccountId) : IntegrationEvent(StoreId);

public sealed record DeliveryCompletedIntegrationEvent(Guid DeliveryId, Guid OrderId, Guid StoreId, bool WithCode) : IntegrationEvent(StoreId);

/// <summary>Corrida da Rede MAWI concluída: consumido por couriers para crédito idempotente na carteira (SPEC-LOG-002 / SPEC-LOG-003).</summary>
public sealed record NetworkDeliveryCompletedIntegrationEvent(
    Guid DeliveryId,
    Guid OrderId,
    Guid StoreId,
    Guid CourierAccountId,
    long DeliveryFeeCents,
    long CourierPayoutCents,
    long PlatformMarginCents,
    int DurationSeconds,
    DateTimeOffset CompletedAt) : IntegrationEvent(StoreId);

/// <summary>Usada pelo módulo reviews para descobrir o entregador que fez o pedido (SPEC-REV-001).</summary>
public interface IDeliveryReviews
{
    Task<Guid?> GetCourierAccountIdForOrderAsync(Guid orderId, CancellationToken cancellationToken);
}
