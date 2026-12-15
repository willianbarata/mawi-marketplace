using Mawi.Market.SharedKernel.Events;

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

public sealed record PaymentConfirmedIntegrationEvent(Guid PaymentId, Guid OrderId, Guid StoreId, long AmountCents) : IntegrationEvent(StoreId);

public sealed record RefundCompletedIntegrationEvent(Guid RefundId, Guid OrderId, Guid StoreId, long AmountCents) : IntegrationEvent(StoreId);
