using Mawi.Market.SharedKernel.Domain;
using Mawi.Market.SharedKernel.Results;

namespace Mawi.Market.Modules.Payments.Domain;

public static class PaymentErrors
{
    public static readonly Error OrderNotFound = Error.NotFound("payments.order_not_found", "Pedido não encontrado.");
    public static readonly Error NotPayable = Error.Conflict("payments.not_payable", "Este pedido não está esperando pagamento pelo app.");
    public static readonly Error CardTokenRequired = Error.Validation("payments.card_token_required", "Informe o cartão.");
    public static readonly Error CardDeclined = Error.Validation("payments.card_declined", "Pagamento recusado pelo emissor do cartão. Tente outro cartão ou Pix.");
    public static readonly Error InvalidSignature = Error.Unauthorized("payments.invalid_signature", "Assinatura do webhook inválida.");
    public static readonly Error RefundTooBig = Error.Validation("payments.refund_too_big", "O estorno passa do valor ainda não estornado.");
    public static readonly Error NotFound = Error.NotFound("payments.not_found", "Pagamento não encontrado.");
}

public enum PaymentStatus
{
    Pending = 0,
    Captured = 1,
    PartiallyRefunded = 2,
    Refunded = 3,
    Failed = 4,
    Expired = 5,
}

/// <summary>Estorno com o split revertido na proporção do pagamento (RN-PAY-03).</summary>
public sealed record Refund(Guid Id, long AmountCents, long SellerPartCents, long CommissionPartCents, string Reason, DateTimeOffset At, string? ProviderRefundId);

/// <summary>Pagamento de um pedido pelo app, com split loja/MAWI (SPEC-PAY-001). O dinheiro não passa pela conta do MAWI.</summary>
public sealed class Payment : AggregateRoot<Guid>, IOwnedBySeller
{
    private Payment()
    {
    }

    private Payment(Guid id)
        : base(id)
    {
    }

    public Guid SellerId { get; private set; }

    public Guid OrderId { get; private set; }

    /// <summary>Pedido-pai quando este pagamento faz parte de uma cobrança única multi-loja (SPEC-MKT-001).</summary>
    public Guid? CheckoutId { get; private set; }

    public Guid CustomerId { get; private set; }

    /// <summary>pix ou card.</summary>
    public string Method { get; private set; } = string.Empty;

    public long AmountCents { get; private set; }

    public int CommissionBps { get; private set; }

    public long CommissionCents { get; private set; }

    public long SellerNetCents => AmountCents - CommissionCents;

    public PaymentStatus Status { get; private set; }

    public string Provider { get; private set; } = string.Empty;

    public string? ProviderPaymentId { get; private set; }

    /// <summary>Pix copia e cola (o app desenha o QR a partir dele).</summary>
    public string? PixCode { get; private set; }

    public DateTimeOffset? ExpiresAt { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? ConfirmedAt { get; private set; }

    public string? FailureReason { get; private set; }

    public List<Refund> Refunds { get; private set; } = [];

    public long RefundedCents => Refunds.Sum(r => r.AmountCents);

    public static long Commission(long amountCents, int bps) => (long)Math.Round(amountCents * bps / 10_000m, MidpointRounding.AwayFromZero);

    public static Payment Start(Guid orderId, Guid sellerId, Guid customerId, string method, long amountCents, int commissionBps, string provider, DateTimeOffset now, Guid? checkoutId = null) => new(Ids.New())
    {
        OrderId = orderId,
        SellerId = sellerId,
        CheckoutId = checkoutId,
        CustomerId = customerId,
        Method = method,
        AmountCents = amountCents,
        CommissionBps = commissionBps,
        CommissionCents = Commission(amountCents, commissionBps),
        Status = PaymentStatus.Pending,
        Provider = provider,
        CreatedAt = now,
    };

    public void Attach(string providerPaymentId, string? pixCode, DateTimeOffset? expiresAt)
    {
        ProviderPaymentId = providerPaymentId;
        PixCode = pixCode;
        ExpiresAt = expiresAt;
    }

    /// <summary>Confirmado pelo PSP (webhook verificado + consulta, RN-PAY-01). Repetido não muda nada (RN-PAY-02).</summary>
    public bool Capture(DateTimeOffset now)
    {
        if (Status != PaymentStatus.Pending)
        {
            return false;
        }

        Status = PaymentStatus.Captured;
        ConfirmedAt = now;
        return true;
    }

    public bool Fail(PaymentStatus status, string reason)
    {
        if (Status != PaymentStatus.Pending)
        {
            return false;
        }

        Status = status;
        FailureReason = reason;
        return true;
    }

    /// <summary>Parte da loja e do MAWI de um estorno: comissão proporcional, o resto sai da loja (CA-PAY-03).</summary>
    public Result<Refund> PlanRefund(long amountCents, string reason, DateTimeOffset now)
    {
        if (Status is not (PaymentStatus.Captured or PaymentStatus.PartiallyRefunded) || amountCents <= 0)
        {
            return PaymentErrors.NotPayable;
        }

        if (amountCents > AmountCents - RefundedCents)
        {
            return PaymentErrors.RefundTooBig;
        }

        var commissionPart = (long)Math.Round(amountCents * (decimal)CommissionCents / AmountCents, MidpointRounding.AwayFromZero);
        return new Refund(Ids.New(), amountCents, amountCents - commissionPart, commissionPart, reason.Length > 200 ? reason[..200] : reason, now, null);
    }

    public void Apply(Refund refund)
    {
        Refunds = [.. Refunds, refund];
        Status = RefundedCents >= AmountCents ? PaymentStatus.Refunded : PaymentStatus.PartiallyRefunded;
    }
}

/// <summary>Comissão de pedido pago na entrega: débito da loja, descontado do próximo repasse ou faturado (RN-PAY-04).</summary>
public sealed class SellerDebit : AggregateRoot<Guid>, IOwnedBySeller
{
    private SellerDebit()
    {
    }

    private SellerDebit(Guid id)
        : base(id)
    {
    }

    public Guid SellerId { get; private set; }

    public Guid OrderId { get; private set; }

    public int OrderNumber { get; private set; }

    public long OrderTotalCents { get; private set; }

    public long AmountCents { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? SettledAt { get; private set; }

    public static SellerDebit ForOrder(Guid sellerId, Guid orderId, int number, long totalCents, int commissionBps, DateTimeOffset now) => new(Ids.New())
    {
        SellerId = sellerId,
        OrderId = orderId,
        OrderNumber = number,
        OrderTotalCents = totalCents,
        AmountCents = Payment.Commission(totalCents, commissionBps),
        CreatedAt = now,
    };
}

/// <summary>Evento de webhook já tratado (idempotência pelo id do evento do PSP, RN-PAY-02).</summary>
public sealed class ProcessedWebhook
{
    private ProcessedWebhook()
    {
    }

    public ProcessedWebhook(string id, DateTimeOffset receivedAt)
    {
        Id = id;
        ReceivedAt = receivedAt;
    }

    public string Id { get; private set; } = string.Empty;

    public DateTimeOffset ReceivedAt { get; private set; }
}

/// <summary>Cobrança única de um checkout multi-loja (SPEC-MKT-001 RN-MKT1-04). Cada loja tem seu Payment vinculado por CheckoutId.</summary>
public sealed class CheckoutCharge : AggregateRoot<Guid>
{
    private CheckoutCharge()
    {
    }

    private CheckoutCharge(Guid id)
        : base(id)
    {
    }

    public Guid CheckoutId { get; private set; }

    public Guid CustomerId { get; private set; }

    public string Method { get; private set; } = string.Empty;

    public long TotalAmountCents { get; private set; }

    public long RefundedCents { get; private set; }

    public PaymentStatus Status { get; private set; }

    public string Provider { get; private set; } = string.Empty;

    public string? ProviderPaymentId { get; private set; }

    public string? PixCode { get; private set; }

    public DateTimeOffset? ExpiresAt { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? ConfirmedAt { get; private set; }

    public string? FailureReason { get; private set; }

    public static CheckoutCharge Start(Guid checkoutId, Guid customerId, string method, long totalAmountCents, string provider, DateTimeOffset now) => new(Ids.New())
    {
        CheckoutId = checkoutId,
        CustomerId = customerId,
        Method = method,
        TotalAmountCents = totalAmountCents,
        Status = PaymentStatus.Pending,
        Provider = provider,
        CreatedAt = now,
    };

    public void Attach(string providerPaymentId, string? pixCode, DateTimeOffset? expiresAt)
    {
        ProviderPaymentId = providerPaymentId;
        PixCode = pixCode;
        ExpiresAt = expiresAt;
    }

    public bool Capture(DateTimeOffset now)
    {
        if (Status != PaymentStatus.Pending)
        {
            return false;
        }

        Status = PaymentStatus.Captured;
        ConfirmedAt = now;
        return true;
    }

    public bool Fail(PaymentStatus status, string reason)
    {
        if (Status != PaymentStatus.Pending)
        {
            return false;
        }

        Status = status;
        FailureReason = reason;
        return true;
    }

    public void ApplyRefund(long amountCents)
    {
        if (amountCents <= 0)
        {
            return;
        }

        RefundedCents = Math.Min(TotalAmountCents, RefundedCents + amountCents);
        Status = RefundedCents >= TotalAmountCents ? PaymentStatus.Refunded : PaymentStatus.PartiallyRefunded;
    }
}
