using Mawi.Market.SharedKernel.Events;
using Mawi.Market.SharedKernel.Results;

namespace Mawi.Market.Modules.Ordering.Contracts;

public static class OrderingModuleInfo
{
    public const string Code = "ordering";
    public const string Schema = "ordering";
}

/// <summary>Estados do pedido como texto (iguais aos da API, RN-ORD-05).</summary>
public static class OrderStatuses
{
    public const string AwaitingPayment = "awaiting_payment";
    public const string AwaitingAcceptance = "awaiting_acceptance";
    public const string Accepted = "accepted";
    public const string Preparing = "preparing";
    public const string Ready = "ready";
    public const string OutForDelivery = "out_for_delivery";
    public const string Delivered = "delivered";
    public const string Rejected = "rejected";
    public const string Expired = "expired";
    public const string Cancelled = "cancelled";
}

public static class PaymentMethodNames
{
    public const string Pix = "pix";
    public const string Card = "card";
    public const string CashOnDelivery = "cash_on_delivery";
    public const string CardOnDelivery = "card_on_delivery";
}

/// <summary>O que o pagamento precisa saber do pedido (SPEC-PAY-001).</summary>
public sealed record OrderForPayment(Guid OrderId, Guid SellerId, Guid CustomerId, int Number, string SellerName, long TotalCents, string PaymentMethod, string Status, int CommissionBps, Guid? CheckoutId = null);

/// <summary>O que o pagamento único multi-loja precisa saber do pedido-pai (SPEC-MKT-001).</summary>
public sealed record CheckoutForPayment(Guid CheckoutId, Guid CustomerId, string PaymentMethod, long TotalCents, IReadOnlyList<OrderForPayment> Orders);

/// <summary>Usada pelo módulo payments: dados do pedido/checkout e confirmação do pagamento.</summary>
public interface IOrderPayments
{
    Task<OrderForPayment?> GetAsync(Guid orderId, CancellationToken cancellationToken);

    /// <summary>Pagamento confirmado (webhook verificado + consulta ao PSP): o pedido vai para a loja.</summary>
    Task<Result> MarkPaidAsync(Guid orderId, CancellationToken cancellationToken);

    /// <summary>Pix vencido ou cartão recusado: o pedido é cancelado antes de chegar à loja (RN-PAY-05).</summary>
    Task CancelUnpaidAsync(Guid orderId, string reason, CancellationToken cancellationToken);

    Task<CheckoutForPayment?> GetCheckoutAsync(Guid checkoutId, CancellationToken cancellationToken);

    /// <summary>Pagamento único confirmado: todos os subpedidos do checkout vão para as respectivas lojas (CA-MKT-01).</summary>
    Task<Result> MarkCheckoutPaidAsync(Guid checkoutId, CancellationToken cancellationToken);

    /// <summary>Pix único vencido: todos os subpedidos do checkout são cancelados e têm estoque liberado (CA-MKT1-05).</summary>
    Task CancelUnpaidCheckoutAsync(Guid checkoutId, string reason, CancellationToken cancellationToken);
}

public sealed record OrderLineForDelivery(Guid LineId, string Name, int Quantity, long TotalCents, IReadOnlyDictionary<string, string> Attributes, int? MinimumAge, bool Removed);

/// <summary>O que a entrega precisa do pedido (SPEC-DLV-001).</summary>
public sealed record OrderForDelivery(
    Guid OrderId,
    Guid SellerId,
    Guid CustomerId,
    int Number,
    string Status,
    string? CustomerName,
    string? CustomerPhone,
    string AddressText,
    string? AddressReference,
    double Latitude,
    double Longitude,
    long TotalCents,
    string PaymentMethod,
    string? DeliveryCode,
    IReadOnlyList<OrderLineForDelivery> Lines,
    long DeliveryFeeCents = 0);

/// <summary>Usada pelo módulo delivery: saída, conclusão e item que volta (documento, RN-DLV-08).</summary>
public interface IOrderDeliveries
{
    Task<OrderForDelivery?> GetAsync(Guid orderId, CancellationToken cancellationToken);

    Task<Result> MarkOutForDeliveryAsync(Guid orderId, Guid courierAccountId, CancellationToken cancellationToken);

    Task<Result> MarkDeliveredAsync(Guid orderId, Guid courierAccountId, CancellationToken cancellationToken);

    /// <summary>Tira as linhas do pedido com estorno parcial (a taxa de entrega não volta).</summary>
    Task<Result> RemoveLinesAsync(Guid orderId, IReadOnlyCollection<Guid> lineIds, string reason, Guid courierAccountId, CancellationToken cancellationToken);

    /// <summary>Cancelamento sem entregador disponível na Rede MAWI (RN-LOG-05): estorno integral sem penalidade para a loja.</summary>
    Task<Result> CancelNoCourierAsync(Guid orderId, Guid byAccountId, string reason, CancellationToken cancellationToken);
}

/// <summary>O que a avaliação precisa saber do pedido (SPEC-REV-001 RN-REV-01/03/08).</summary>
public sealed record OrderForReview(Guid OrderId, Guid SellerId, Guid CustomerId, string Status, DateTimeOffset? DeliveredAt);

public interface IOrderReviews
{
    Task<OrderForReview?> GetForReviewAsync(Guid orderId, CancellationToken cancellationToken);
}

/// <summary>O que o suporte precisa saber do pedido (SPEC-SUP-001).</summary>
public sealed record OrderForSupport(
    Guid OrderId,
    Guid SellerId,
    Guid CustomerId,
    int Number,
    string SellerName,
    string Status,
    string PaymentMethod,
    long TotalCents,
    DateTimeOffset? DeliveredAt);

public interface IOrderSupport
{
    Task<OrderForSupport?> GetForSupportAsync(Guid orderId, CancellationToken cancellationToken);
}

public sealed record OrderPlacedIntegrationEvent(Guid OrderId, Guid StoreId, Guid CustomerId, int Number, long TotalCents, string PaymentMethod) : IntegrationEvent(StoreId);

public sealed record OrderStatusChangedIntegrationEvent(Guid OrderId, Guid StoreId, Guid CustomerId, string Status, int Number = 0) : IntegrationEvent(StoreId);

public sealed record SubstitutionProposedIntegrationEvent(Guid OrderId, Guid StoreId, Guid CustomerId, int Number, Guid LineId, DateTimeOffset ExpiresAt) : IntegrationEvent(StoreId);

/// <summary>Solicitação de devolução ou arrependimento aberta pelo consumidor (SPEC-MKT-002 / SPEC-PRT-001).</summary>
public sealed record ReturnRequestedIntegrationEvent(
    Guid ReturnId,
    Guid OrderId,
    Guid StoreId,
    int OrderNumber,
    string Reason,
    long RefundAmountCents) : IntegrationEvent(StoreId);

// ---------- Gateway da API de Parceiros (SPEC-PRT-001) ----------

public sealed record PartnerOrderLineSnapshot(
    Guid LineId,
    Guid? VariantId,
    string Name,
    int Quantity,
    long UnitPriceCents,
    long TotalCents,
    string? Notes,
    bool Removed);

public sealed record PartnerOrderSnapshot(
    Guid OrderId,
    Guid StoreId,
    int Number,
    string Status,
    string PaymentMethod,
    string FulfillmentMode,
    long SubtotalCents,
    long DeliveryFeeCents,
    long TotalCents,
    string? CustomerName,
    string AddressText,
    string? Notes,
    string? FiscalKey,
    DateTimeOffset PlacedAt,
    DateTimeOffset? AcceptDeadline,
    DateTimeOffset? PromisedAt,
    int? PrepMinutes,
    IReadOnlyList<PartnerOrderLineSnapshot> Lines);

/// <summary>Operações de pedido expostas ao módulo <c>partners</c> (SPEC-PRT-001).</summary>
public interface IOrderingPartnerGateway
{
    Task<IReadOnlyList<PartnerOrderSnapshot>> ListOrdersAsync(Guid sellerId, bool activeOnly, int days, CancellationToken cancellationToken);

    Task<PartnerOrderSnapshot?> GetOrderAsync(Guid sellerId, Guid orderId, CancellationToken cancellationToken);

    Task<Result<PartnerOrderSnapshot>> AcceptOrderAsync(Guid sellerId, Guid orderId, Guid actorId, int? prepMinutes, CancellationToken cancellationToken);

    Task<Result<PartnerOrderSnapshot>> RejectOrderAsync(Guid sellerId, Guid orderId, Guid actorId, string reason, CancellationToken cancellationToken);

    Task<Result<PartnerOrderSnapshot>> AdvanceStatusAsync(Guid sellerId, Guid orderId, Guid actorId, string targetStatus, string? pickupCode, CancellationToken cancellationToken);

    Task<Result<PartnerOrderSnapshot>> SetFiscalKeyAsync(Guid sellerId, Guid orderId, Guid actorId, string fiscalKey, CancellationToken cancellationToken);
}
