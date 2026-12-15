using Mawi.Market.SharedKernel.Events;

namespace Mawi.Market.Modules.Delivery.Contracts;

public static class DeliveryModuleInfo
{
    public const string Code = "delivery";
    public const string Schema = "delivery";
}

public sealed record DeliveryStartedIntegrationEvent(Guid DeliveryId, Guid OrderId, Guid StoreId, Guid CourierAccountId) : IntegrationEvent(StoreId);

public sealed record DeliveryCompletedIntegrationEvent(Guid DeliveryId, Guid OrderId, Guid StoreId, bool WithCode) : IntegrationEvent(StoreId);
