using Mawi.Market.SharedKernel.Events;
using Mawi.Market.SharedKernel.Results;

namespace Mawi.Market.Modules.Payments.Contracts;

public static class PaymentsModuleInfo
{
    public const string Code = "payments";
    public const string Schema = "payments";
}

public static class PaymentsPermissions
{
    /// <summary>Operador que faz estorno manual (backoffice), sempre auditado.</summary>
    public const string Refund = "payments.refund";
}

/// <summary>Usada pelo pedido: estornos e liquidação do pedido pago na entrega (SPEC-PAY-001).</summary>
public interface IOrderSettlement
{
    /// <summary>Comissão do MAWI em pontos-base para a loja agora (RN-PAY-08). Padrão do piloto: 10%.</summary>
    Task<int> CommissionBpsAsync(Guid sellerId, CancellationToken cancellationToken);

    /// <summary>Formas de pagamento pelo app aceitas pela loja (RN-PAY-07: sem subconta no PSP, só na entrega).</summary>
    Task<bool> AcceptsOnlineAsync(Guid sellerId, CancellationToken cancellationToken);

    /// <summary>Estorno (parcial ou total) do que foi pago pelo app, com o split revertido proporcionalmente (RN-PAY-03).</summary>
    Task RefundAsync(Guid orderId, long amountCents, string reason, CancellationToken cancellationToken);

    /// <summary>Pedido entregue: pago na entrega vira débito de comissão da loja (RN-PAY-04).</summary>
    Task OrderDeliveredAsync(Guid orderId, CancellationToken cancellationToken);
}

public sealed record PaymentConfirmedIntegrationEvent(
    Guid PaymentId,
    Guid OrderId,
    Guid StoreId,
    long AmountCents,
    string Method = "pix",
    long CommissionCents = 0,
    long SellerNetCents = 0,
    int OrderNumber = 0,
    DateTimeOffset ConfirmedAt = default) : IntegrationEvent(StoreId);

public sealed record RefundCompletedIntegrationEvent(
    Guid RefundId,
    Guid OrderId,
    Guid StoreId,
    long AmountCents,
    long SellerPartCents = 0,
    long CommissionPartCents = 0,
    string Reason = "",
    DateTimeOffset RefundedAt = default) : IntegrationEvent(StoreId);

public sealed record SellerDebitRecordedIntegrationEvent(
    Guid DebitId,
    Guid OrderId,
    Guid StoreId,
    int OrderNumber,
    long OrderTotalCents,
    long CommissionCents,
    DateTimeOffset RecordedAt) : IntegrationEvent(StoreId);

public sealed record PaymentsReconciliationTotals(
    long OnlineGrossCents,
    long OnlineCommissionCents,
    long OnlineNetCents,
    long RefundedGrossCents,
    long RefundedCommissionCents,
    long RefundedSellerCents,
    long OnDeliveryGrossCents,
    long OnDeliveryCommissionCents,
    int PaymentCount,
    int RefundCount,
    int DebitCount);

/// <summary>Consulta de totais de pagamentos/estornos/débitos para conciliação do módulo finance (RN-FIN-09).</summary>
public interface IPaymentsReconciliation
{
    Task<PaymentsReconciliationTotals> GetSellerPeriodTotalsAsync(Guid sellerId, DateTimeOffset fromUtc, DateTimeOffset toUtc, CancellationToken cancellationToken);
}

public sealed record SupportRefundResult(Guid RefundId, long AmountCents, long SellerPartCents, long CommissionPartCents, long TotalRefundedCents);

/// <summary>Estorno acionado pelo módulo support (SPEC-SUP-001 RN-SUP-06 / CA-SUP-04).</summary>
public interface IPaymentRefunds
{
    Task<Result<SupportRefundResult>> RefundForSupportAsync(Guid orderId, long amountCents, string reason, CancellationToken cancellationToken);
}
