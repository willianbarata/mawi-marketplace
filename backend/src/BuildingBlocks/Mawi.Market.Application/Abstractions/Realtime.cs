namespace Mawi.Market.Application.Abstractions;

/// <summary>Nomes padronizados dos grupos SignalR (SPEC-RT-001 RN-RT-01).</summary>
public static class RealtimeGroups
{
    public static string Seller(Guid sellerId) => $"seller:{sellerId}";

    public static string Order(Guid orderId) => $"order:{orderId}";

    public static string Courier(Guid accountId) => $"courier:{accountId}";

    public static string Chat(Guid conversationId) => $"chat:{conversationId}";
}

/// <summary>Eventos trafegados no hub SignalR (SPEC-RT-001 RN-RT-02: nunca incluem dados pessoais).</summary>
public static class RealtimeEvents
{
    public const string OrderPlaced = "order.placed";
    public const string OrderStatusChanged = "order.status_changed";
    public const string SubstitutionProposed = "order.substitution_proposed";
    public const string DeliveryPosition = "delivery.position";
    public const string CourierAssigned = "delivery.courier_assigned";
    public const string DeliveryStatusChanged = "delivery.status_changed";
    public const string ChatMessageReceived = "chat.message_received";
    public const string ChatOfferUpdated = "chat.offer_updated";
    public const string CourierOfferReceived = "courier.offer_received";
    public const string CourierOfferExpired = "courier.offer_expired";
    public const string DispatchNoCourierFound = "dispatch.no_courier_found";
}

/// <summary>Publicação de eventos em tempo real para grupos autenticados (implementada via SignalR em Mawi.Market.Web).</summary>
public interface IRealtimePublisher
{
    Task PublishAsync(string group, string eventName, object payload, DateTimeOffset? occurredAt = null, CancellationToken cancellationToken = default);

    /// <summary>Envia posição do entregador ao grupo do pedido, respeitando o limite máximo de 1 envio a cada 5 s (RN-RT-06).</summary>
    Task PublishPositionAsync(Guid orderId, double latitude, double longitude, DateTimeOffset at, CancellationToken cancellationToken = default);

    /// <summary>Limpa o estado de throttling da entrega concluída.</summary>
    void ClearPositionThrottle(Guid orderId);
}

/// <summary>Autorização de entrada em grupos SignalR com a mesma regra da rota REST equivalente (RN-RT-01).</summary>
public interface IRealtimeGroupAuthorizer
{
    Task<bool> CanJoinSellerAsync(Guid accountId, Guid sellerId, CancellationToken cancellationToken);

    Task<bool> CanJoinOrderAsync(Guid accountId, Guid orderId, CancellationToken cancellationToken);
}

/// <summary>Autorização de entrada em grupos SignalR de chat do Desapega (SPEC-CHT-001 RN-CHT-01).</summary>
public interface IChatGroupAuthorizer
{
    Task<bool> CanJoinChatAsync(Guid accountId, Guid conversationId, CancellationToken cancellationToken);
}
