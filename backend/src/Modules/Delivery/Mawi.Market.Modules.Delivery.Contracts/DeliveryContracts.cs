using Mawi.Market.SharedKernel.Events;

namespace Mawi.Market.Modules.Delivery.Contracts;

public static class DeliveryModuleInfo
{
    public const string Code = "delivery";
    public const string Schema = "delivery";
}

public sealed record CourierAssignedIntegrationEvent(Guid DeliveryId, Guid OrderId, Guid StoreId, Guid CourierAccountId, int OrderNumber) : IntegrationEvent(StoreId);

public sealed record DeliveryStartedIntegrationEvent(Guid DeliveryId, Guid OrderId, Guid StoreId, Guid CourierAccountId) : IntegrationEvent(StoreId);

public sealed record DeliveryCompletedIntegrationEvent(Guid DeliveryId, Guid OrderId, Guid StoreId, bool WithCode) : IntegrationEvent(StoreId);

/// <summary>Usada pelo módulo reviews para descobrir o entregador que fez o pedido (SPEC-REV-001).</summary>
public interface IDeliveryReviews
{
    Task<Guid?> GetCourierAccountIdForOrderAsync(Guid orderId, CancellationToken cancellationToken);
}
