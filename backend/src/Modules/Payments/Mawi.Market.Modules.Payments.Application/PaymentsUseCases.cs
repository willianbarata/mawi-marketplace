using System.Text.Json;
using Mawi.Market.Application.Abstractions;
using Mawi.Market.Application.Events;
using Mawi.Market.Application.Messaging;
using Mawi.Market.Modules.Audit.Contracts;
using Mawi.Market.Modules.Ordering.Contracts;
using Mawi.Market.Modules.Payments.Contracts;
using Mawi.Market.Modules.Payments.Domain;
using Mawi.Market.SharedKernel.Results;
using Mawi.Market.SharedKernel.Time;
using Microsoft.Extensions.Logging;

namespace Mawi.Market.Modules.Payments.Application;

public sealed class PaymentsOptions
{
    public const string Section = "Payments";

    /// <summary>"simulated" até o ADR-005 escolher o PSP.</summary>
    public string Provider { get; set; } = "simulated";

    /// <summary>Segredo do webhook (no cofre em produção).</summary>
    public string WebhookSecret { get; set; } = "dev-webhook-secret-troque-em-producao";

    /// <summary>Comissão padrão do piloto em pontos-base (10%) até a precificação (F0-PR).</summary>
    public int CommissionBps { get; set; } = 1000;

    public int PixMinutes { get; set; } = 15;
}

public sealed record SplitPart(long SellerCents, long CommissionCents);

/// <summary>Split por loja em uma cobrança única multi-loja (SPEC-MKT-001).</summary>
public sealed record SellerSplitPart(Guid SellerId, long SellerCents, long CommissionCents);

public sealed record PixCharge(string ProviderPaymentId, string PixCode, DateTimeOffset ExpiresAt);

public sealed record CardCharge(string ProviderPaymentId, bool Approved);

/// <summary>Status do pagamento consultado no PSP: paid, pending, failed ou expired.</summary>
public static class ProviderStatus
{
    public const string Paid = "paid";
    public const string Pending = "pending";
    public const string Failed = "failed";
    public const string Expired = "expired";
}

/// <summary>Porta do PSP (ADR-005). Adaptadores: simulado (dev/testes) e o real, quando escolhido.</summary>
public interface IPaymentGateway
{
    string Name { get; }

    Task<PixCharge> CreatePixAsync(Guid paymentId, long amountCents, SplitPart split, DateTimeOffset expiresAt, CancellationToken cancellationToken);

    Task<CardCharge> ChargeCardAsync(Guid paymentId, string cardToken, long amountCents, SplitPart split, CancellationToken cancellationToken);

    Task<PixCharge> CreateMultiPixAsync(Guid chargeId, long totalAmountCents, IReadOnlyList<SellerSplitPart> splits, DateTimeOffset expiresAt, CancellationToken cancellationToken);

    Task<CardCharge> ChargeMultiCardAsync(Guid chargeId, string cardToken, long totalAmountCents, IReadOnlyList<SellerSplitPart> splits, CancellationToken cancellationToken);

    Task<string> RefundAsync(string providerPaymentId, long amountCents, SplitPart split, CancellationToken cancellationToken);

    Task<string> GetStatusAsync(string providerPaymentId, CancellationToken cancellationToken);

    bool VerifySignature(string body, string? signature);
}

public interface IPaymentsStore
{
    Task<Payment?> LatestForOrderAsync(Guid orderId, CancellationToken cancellationToken);

    Task<Payment?> ByProviderIdAsync(string providerPaymentId, CancellationToken cancellationToken);

    Task<Payment?> GetOfAnyAsync(Guid paymentId, CancellationToken cancellationToken);

    Task<IReadOnlyList<Payment>> ListPendingExpiredAsync(DateTimeOffset now, CancellationToken cancellationToken);

    Task<CheckoutCharge?> LatestChargeForCheckoutAsync(Guid checkoutId, CancellationToken cancellationToken);

    Task<CheckoutCharge?> ChargeByProviderIdAsync(string providerPaymentId, CancellationToken cancellationToken);

    Task<IReadOnlyList<CheckoutCharge>> ListPendingExpiredChargesAsync(DateTimeOffset now, CancellationToken cancellationToken);

    Task<IReadOnlyList<Payment>> ListForCheckoutAsync(Guid checkoutId, CancellationToken cancellationToken);

    Task<IReadOnlyList<Payment>> ListSellerPaymentsAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<SellerDebit>> ListSellerDebitsAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<Payment>> ListPaymentsBySellerAsync(Guid sellerId, CancellationToken cancellationToken);

    Task<IReadOnlyList<SellerDebit>> ListDebitsBySellerInRangeAsync(Guid sellerId, DateTimeOffset fromUtc, DateTimeOffset toUtc, CancellationToken cancellationToken);

    Task<bool> DebitExistsAsync(Guid orderId, CancellationToken cancellationToken);

    /// <summary>Registra o evento; falso se já tinha sido tratado (RN-PAY-02).</summary>
    Task<bool> TryMarkWebhookAsync(string eventId, DateTimeOffset now, CancellationToken cancellationToken);

    void Add(Payment payment);

    void Add(CheckoutCharge charge);

    void Add(SellerDebit debit);

    Task SaveChangesAsync(CancellationToken cancellationToken);
}

public sealed record PaymentDto(Guid Id, Guid OrderId, string Method, string Status, long AmountCents, string? PixCode, DateTimeOffset? ExpiresAt, long RefundedCents, string? FailureReason);

public sealed record CheckoutPaymentOrderDto(Guid OrderId, Guid SellerId, string Status, long AmountCents, long RefundedCents);

public sealed record CheckoutPaymentDto(
    Guid Id,
    Guid CheckoutId,
    string Method,
    string Status,
    long TotalAmountCents,
    string? PixCode,
    DateTimeOffset? ExpiresAt,
    long RefundedCents,
    string? FailureReason,
    IReadOnlyList<CheckoutPaymentOrderDto> Orders);

public sealed record PayoutLineDto(Guid OrderId, string Kind, long OrderTotalCents, long CommissionCents, long NetCents, long RefundedCents, DateTimeOffset At);

public sealed record PayoutsDto(long ReceivedNetCents, long PendingDebitCents, IReadOnlyList<PayoutLineDto> Lines);

/// <summary>Corpo do webhook (formato do adaptador simulado; o real traduz para este).</summary>
public sealed record WebhookEvent(string EventId, string Type, string ProviderPaymentId);

internal static class PaymentMap
{
    public static string Status(PaymentStatus s) => s switch
    {
        PaymentStatus.Pending => "pending",
        PaymentStatus.Captured => "captured",
        PaymentStatus.PartiallyRefunded => "partially_refunded",
        PaymentStatus.Refunded => "refunded",
        PaymentStatus.Failed => "failed",
        _ => "expired",
    };

    public static PaymentDto Dto(Payment p) => new(p.Id, p.OrderId, p.Method, Status(p.Status), p.AmountCents, p.Status == PaymentStatus.Pending ? p.PixCode : null, p.ExpiresAt, p.RefundedCents, p.FailureReason);

    public static CheckoutPaymentDto CheckoutDto(CheckoutCharge c, IReadOnlyList<Payment> payments) => new(
        c.Id,
        c.CheckoutId,
        c.Method,
        Status(c.Status),
        c.TotalAmountCents,
        c.Status == PaymentStatus.Pending ? c.PixCode : null,
        c.ExpiresAt,
        c.RefundedCents,
        c.FailureReason,
        payments.Select(p => new CheckoutPaymentOrderDto(p.OrderId, p.SellerId, Status(p.Status), p.AmountCents, p.RefundedCents)).ToList());

    public static SplitPart Split(long amountCents, long commissionCents) => new(amountCents - commissionCents, commissionCents);
}

/// <summary>Confirmação: consulta o PSP antes de dar o pedido como pago (RN-PAY-01).</summary>
internal sealed class Confirmation(IPaymentsStore store, IPaymentGateway gateway, IOrderPayments orders, ISellerContextSetter scope, IEventBus bus, IClock clock, ILogger<Confirmation> logger)
{
    public async Task SyncAsync(Payment payment, CancellationToken cancellationToken)
    {
        if (payment.ProviderPaymentId is null)
        {
            return;
        }

        var status = await gateway.GetStatusAsync(payment.ProviderPaymentId, cancellationToken);
        scope.SetSeller(payment.SellerId);
        var now = clock.UtcNow;
        if (status == ProviderStatus.Paid && payment.Capture(now))
        {
            var orderInfo = await orders.GetAsync(payment.OrderId, cancellationToken);
            bus.Publish(new PaymentConfirmedIntegrationEvent(
                payment.Id,
                payment.OrderId,
                payment.SellerId,
                payment.AmountCents,
                payment.Method,
                payment.CommissionCents,
                payment.SellerNetCents,
                orderInfo?.Number ?? 0,
                now));
            await store.SaveChangesAsync(cancellationToken);
            var marked = await orders.MarkPaidAsync(payment.OrderId, cancellationToken);
            if (marked.IsFailure)
            {
                // Pedido já cancelado (ex.: Pix pago depois do prazo): devolve o dinheiro inteiro.
                logger.LogWarning("Pagamento {PaymentId} confirmado com o pedido em outro estado ({Code}); estornando", payment.Id, marked.Error.Code);
                await new Refunds(store, gateway, scope, bus, clock).RefundAsync(payment, payment.AmountCents, "Pedido não estava mais aguardando pagamento", cancellationToken);
            }
        }
        else if (status == ProviderStatus.Failed && payment.Fail(PaymentStatus.Failed, "Recusado pelo emissor"))
        {
            // Cartão recusado: o pedido continua esperando pagamento (outro cartão ou Pix) até o prazo.
            await store.SaveChangesAsync(cancellationToken);
        }
        else if (status == ProviderStatus.Expired && payment.Fail(PaymentStatus.Expired, "Pix vencido"))
        {
            await store.SaveChangesAsync(cancellationToken);
            await orders.CancelUnpaidAsync(payment.OrderId, "Pix vencido", cancellationToken);
        }
    }

    /// <summary>Confirmação/falha/expiração de cobrança única multi-loja (SPEC-MKT-001 RN-MKT1-04/06).</summary>
    public async Task SyncCheckoutAsync(CheckoutCharge charge, CancellationToken cancellationToken)
    {
        if (charge.ProviderPaymentId is null)
        {
            return;
        }

        var status = await gateway.GetStatusAsync(charge.ProviderPaymentId, cancellationToken);
        var now = clock.UtcNow;
        var payments = await store.ListForCheckoutAsync(charge.CheckoutId, cancellationToken);
        var latestByOrder = payments
            .Where(p => p.ProviderPaymentId == charge.ProviderPaymentId)
            .ToList();

        if (status == ProviderStatus.Paid && charge.Capture(now))
        {
            await store.SaveChangesAsync(cancellationToken);
            var checkoutInfo = await orders.GetCheckoutAsync(charge.CheckoutId, cancellationToken);
            var numbersByOrder = checkoutInfo?.Orders.ToDictionary(o => o.OrderId, o => o.Number) ?? new Dictionary<Guid, int>();

            foreach (var payment in latestByOrder)
            {
                if (!payment.Capture(now))
                {
                    continue;
                }

                scope.SetSeller(payment.SellerId);
                bus.Publish(new PaymentConfirmedIntegrationEvent(
                    payment.Id,
                    payment.OrderId,
                    payment.SellerId,
                    payment.AmountCents,
                    payment.Method,
                    payment.CommissionCents,
                    payment.SellerNetCents,
                    numbersByOrder.GetValueOrDefault(payment.OrderId),
                    now));
                await store.SaveChangesAsync(cancellationToken);
            }

            scope.Clear();
            var marked = await orders.MarkCheckoutPaidAsync(charge.CheckoutId, cancellationToken);
            if (marked.IsFailure)
            {
                logger.LogWarning("Cobrança multi-loja {ChargeId} confirmada com checkout em outro estado ({Code}); estornando", charge.Id, marked.Error.Code);
                var refunder = new Refunds(store, gateway, scope, bus, clock);
                foreach (var payment in latestByOrder)
                {
                    await refunder.RefundAsync(payment, payment.AmountCents, "Compra não estava mais aguardando pagamento", cancellationToken);
                }
            }
        }
        else if (status == ProviderStatus.Failed && charge.Fail(PaymentStatus.Failed, "Recusado pelo emissor"))
        {
            await store.SaveChangesAsync(cancellationToken);
            foreach (var payment in latestByOrder)
            {
                if (payment.Fail(PaymentStatus.Failed, "Recusado pelo emissor"))
                {
                    scope.SetSeller(payment.SellerId);
                    await store.SaveChangesAsync(cancellationToken);
                }
            }

            scope.Clear();
        }
        else if (status == ProviderStatus.Expired && charge.Fail(PaymentStatus.Expired, "Pix vencido"))
        {
            await store.SaveChangesAsync(cancellationToken);
            foreach (var payment in latestByOrder)
            {
                if (payment.Fail(PaymentStatus.Expired, "Pix vencido"))
                {
                    scope.SetSeller(payment.SellerId);
                    await store.SaveChangesAsync(cancellationToken);
                }
            }

            scope.Clear();
            await orders.CancelUnpaidCheckoutAsync(charge.CheckoutId, "Pix vencido", cancellationToken);
        }
    }
}

internal sealed class Refunds(IPaymentsStore store, IPaymentGateway gateway, ISellerContextSetter scope, IEventBus bus, IClock clock)
{
    public async Task<Result> RefundAsync(Payment payment, long amountCents, string reason, CancellationToken cancellationToken)
    {
        var planned = payment.PlanRefund(Math.Min(amountCents, payment.AmountCents - payment.RefundedCents), reason, clock.UtcNow);
        if (planned.IsFailure)
        {
            return planned.Error;
        }

        var refund = planned.Value;
        var providerId = await gateway.RefundAsync(payment.ProviderPaymentId!, refund.AmountCents, new SplitPart(refund.SellerPartCents, refund.CommissionPartCents), cancellationToken);
        payment.Apply(refund with { ProviderRefundId = providerId });
        scope.SetSeller(payment.SellerId);
        bus.Publish(new RefundCompletedIntegrationEvent(
            refund.Id,
            payment.OrderId,
            payment.SellerId,
            refund.AmountCents,
            refund.SellerPartCents,
            refund.CommissionPartCents,
            refund.Reason,
            refund.At));
        await store.SaveChangesAsync(cancellationToken);

        // RN-MKT1-05 (CA-MKT-02): atualiza o saldo estornado na cobrança única do checkout.
        if (payment.CheckoutId is { } checkoutId && await store.LatestChargeForCheckoutAsync(checkoutId, cancellationToken) is { } charge)
        {
            charge.ApplyRefund(refund.AmountCents);
            await store.SaveChangesAsync(cancellationToken);
        }

        return Result.Success();
    }
}

/// <summary>Paga pelo app: Pix (QR, 15 min) ou cartão tokenizado pelo PSP (RN-PAY-05, 06). Idempotency-Key na rota.</summary>
public sealed record StartPaymentCommand(Guid OrderId, string? CardToken) : ICommand<PaymentDto>;

internal sealed class StartPaymentHandler(IPaymentsStore store, IPaymentGateway gateway, IOrderPayments orders, ICurrentUser user, ISellerContextSetter scope, Confirmation confirmation, PaymentsOptions options, IClock clock)
    : ICommandHandler<StartPaymentCommand, PaymentDto>
{
    public async Task<Result<PaymentDto>> Handle(StartPaymentCommand request, CancellationToken cancellationToken)
    {
        var order = await orders.GetAsync(request.OrderId, cancellationToken);
        if (order is null || order.CustomerId != user.UserId)
        {
            return PaymentErrors.OrderNotFound;
        }

        var existing = await store.LatestForOrderAsync(order.OrderId, cancellationToken);
        if (existing is { Status: PaymentStatus.Pending or PaymentStatus.Captured or PaymentStatus.PartiallyRefunded or PaymentStatus.Refunded })
        {
            return PaymentMap.Dto(existing);
        }

        if (order.Status != OrderStatuses.AwaitingPayment || order.PaymentMethod is not (PaymentMethodNames.Pix or PaymentMethodNames.Card))
        {
            return PaymentErrors.NotPayable;
        }

        if (order.PaymentMethod == PaymentMethodNames.Card && string.IsNullOrWhiteSpace(request.CardToken))
        {
            return PaymentErrors.CardTokenRequired;
        }

        var now = clock.UtcNow;
        var payment = Payment.Start(order.OrderId, order.SellerId, order.CustomerId, order.PaymentMethod, order.TotalCents, order.CommissionBps, gateway.Name, now);
        var split = PaymentMap.Split(payment.AmountCents, payment.CommissionCents);
        scope.SetSeller(order.SellerId);
        store.Add(payment);

        if (order.PaymentMethod == PaymentMethodNames.Pix)
        {
            var pix = await gateway.CreatePixAsync(payment.Id, payment.AmountCents, split, now.AddMinutes(options.PixMinutes), cancellationToken);
            payment.Attach(pix.ProviderPaymentId, pix.PixCode, pix.ExpiresAt);
            await store.SaveChangesAsync(cancellationToken);
            return PaymentMap.Dto(payment);
        }

        var card = await gateway.ChargeCardAsync(payment.Id, request.CardToken!.Trim(), payment.AmountCents, split, cancellationToken);
        payment.Attach(card.ProviderPaymentId, null, null);
        await store.SaveChangesAsync(cancellationToken);
        await confirmation.SyncAsync(payment, cancellationToken);
        return payment.Status == PaymentStatus.Failed ? PaymentErrors.CardDeclined : PaymentMap.Dto(payment);
    }
}

public sealed record GetPaymentQuery(Guid OrderId) : IQuery<PaymentDto>;

internal sealed class GetPaymentHandler(IPaymentsStore store, ICurrentUser user) : IQueryHandler<GetPaymentQuery, PaymentDto>
{
    public async Task<Result<PaymentDto>> Handle(GetPaymentQuery request, CancellationToken cancellationToken) =>
        await store.LatestForOrderAsync(request.OrderId, cancellationToken) is { } p && p.CustomerId == user.UserId ? PaymentMap.Dto(p) : PaymentErrors.NotFound;
}

/// <summary>Pagamento único de um checkout multi-loja com split por loja (SPEC-MKT-001 RN-MKT1-04).</summary>
public sealed record StartCheckoutPaymentCommand(Guid CheckoutId, string? CardToken) : ICommand<CheckoutPaymentDto>;

internal sealed class StartCheckoutPaymentHandler(
    IPaymentsStore store,
    IPaymentGateway gateway,
    IOrderPayments orders,
    ICurrentUser user,
    ISellerContextSetter scope,
    Confirmation confirmation,
    PaymentsOptions options,
    IClock clock)
    : ICommandHandler<StartCheckoutPaymentCommand, CheckoutPaymentDto>
{
    public async Task<Result<CheckoutPaymentDto>> Handle(StartCheckoutPaymentCommand request, CancellationToken cancellationToken)
    {
        var checkout = await orders.GetCheckoutAsync(request.CheckoutId, cancellationToken);
        if (checkout is null || checkout.CustomerId != user.UserId)
        {
            return PaymentErrors.OrderNotFound;
        }

        var existingCharge = await store.LatestChargeForCheckoutAsync(checkout.CheckoutId, cancellationToken);
        if (existingCharge is { Status: PaymentStatus.Pending or PaymentStatus.Captured or PaymentStatus.PartiallyRefunded or PaymentStatus.Refunded })
        {
            var existingPayments = await store.ListForCheckoutAsync(checkout.CheckoutId, cancellationToken);
            return PaymentMap.CheckoutDto(existingCharge, existingPayments.Where(p => p.ProviderPaymentId == existingCharge.ProviderPaymentId).ToList());
        }

        if (checkout.Orders.Count == 0
            || checkout.Orders.Any(o => o.Status != OrderStatuses.AwaitingPayment)
            || checkout.PaymentMethod is not (PaymentMethodNames.Pix or PaymentMethodNames.Card))
        {
            return PaymentErrors.NotPayable;
        }

        if (checkout.PaymentMethod == PaymentMethodNames.Card && string.IsNullOrWhiteSpace(request.CardToken))
        {
            return PaymentErrors.CardTokenRequired;
        }

        var now = clock.UtcNow;
        var charge = CheckoutCharge.Start(checkout.CheckoutId, checkout.CustomerId, checkout.PaymentMethod, checkout.TotalCents, gateway.Name, now);
        var subPayments = checkout.Orders
            .Select(o => Payment.Start(o.OrderId, o.SellerId, checkout.CustomerId, checkout.PaymentMethod, o.TotalCents, o.CommissionBps, gateway.Name, now, checkout.CheckoutId))
            .ToList();
        var splits = subPayments.Select(p => new SellerSplitPart(p.SellerId, p.SellerNetCents, p.CommissionCents)).ToList();

        if (checkout.PaymentMethod == PaymentMethodNames.Pix)
        {
            var pix = await gateway.CreateMultiPixAsync(charge.Id, charge.TotalAmountCents, splits, now.AddMinutes(options.PixMinutes), cancellationToken);
            charge.Attach(pix.ProviderPaymentId, pix.PixCode, pix.ExpiresAt);
            store.Add(charge);
            await store.SaveChangesAsync(cancellationToken);

            foreach (var payment in subPayments)
            {
                payment.Attach(pix.ProviderPaymentId, pix.PixCode, pix.ExpiresAt);
                scope.SetSeller(payment.SellerId);
                store.Add(payment);
                await store.SaveChangesAsync(cancellationToken);
            }

            scope.Clear();
            return PaymentMap.CheckoutDto(charge, subPayments);
        }

        var card = await gateway.ChargeMultiCardAsync(charge.Id, request.CardToken!.Trim(), charge.TotalAmountCents, splits, cancellationToken);
        charge.Attach(card.ProviderPaymentId, null, null);
        store.Add(charge);
        await store.SaveChangesAsync(cancellationToken);

        foreach (var payment in subPayments)
        {
            payment.Attach(card.ProviderPaymentId, null, null);
            scope.SetSeller(payment.SellerId);
            store.Add(payment);
            await store.SaveChangesAsync(cancellationToken);
        }

        scope.Clear();
        await confirmation.SyncCheckoutAsync(charge, cancellationToken);
        return charge.Status == PaymentStatus.Failed ? PaymentErrors.CardDeclined : PaymentMap.CheckoutDto(charge, subPayments);
    }
}

public sealed record GetCheckoutPaymentQuery(Guid CheckoutId) : IQuery<CheckoutPaymentDto>;

internal sealed class GetCheckoutPaymentHandler(IPaymentsStore store, ICurrentUser user) : IQueryHandler<GetCheckoutPaymentQuery, CheckoutPaymentDto>
{
    public async Task<Result<CheckoutPaymentDto>> Handle(GetCheckoutPaymentQuery request, CancellationToken cancellationToken)
    {
        var charge = await store.LatestChargeForCheckoutAsync(request.CheckoutId, cancellationToken);
        if (charge is null || charge.CustomerId != user.UserId)
        {
            return PaymentErrors.NotFound;
        }

        var payments = (await store.ListForCheckoutAsync(request.CheckoutId, cancellationToken))
            .Where(p => p.ProviderPaymentId == charge.ProviderPaymentId)
            .ToList();
        return PaymentMap.CheckoutDto(charge, payments);
    }
}

/// <summary>Webhook do PSP: assinatura → evento novo → consulta ao PSP → efeito (RN-PAY-01, 02; CA-PAY-02, 05).</summary>
public sealed record HandleWebhookCommand(string Body, string? Signature) : ICommand;

internal sealed class HandleWebhookHandler(IPaymentsStore store, IPaymentGateway gateway, Confirmation confirmation, IClock clock) : ICommandHandler<HandleWebhookCommand>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<Result> Handle(HandleWebhookCommand request, CancellationToken cancellationToken)
    {
        if (!gateway.VerifySignature(request.Body, request.Signature))
        {
            return PaymentErrors.InvalidSignature;
        }

        WebhookEvent? evt;
        try
        {
            evt = JsonSerializer.Deserialize<WebhookEvent>(request.Body, Json);
        }
        catch (JsonException)
        {
            evt = null;
        }

        if (evt is null || string.IsNullOrWhiteSpace(evt.EventId) || string.IsNullOrWhiteSpace(evt.ProviderPaymentId))
        {
            return Error.Validation("payments.webhook_invalid", "Evento inválido.");
        }

        if (!await store.TryMarkWebhookAsync($"{gateway.Name}:{evt.EventId}", clock.UtcNow, cancellationToken))
        {
            return Result.Success();
        }

        if (await store.ChargeByProviderIdAsync(evt.ProviderPaymentId, cancellationToken) is { } charge)
        {
            await confirmation.SyncCheckoutAsync(charge, cancellationToken);
        }
        else if (await store.ByProviderIdAsync(evt.ProviderPaymentId, cancellationToken) is { } payment)
        {
            await confirmation.SyncAsync(payment, cancellationToken);
        }

        return Result.Success();
    }
}

/// <summary>Estorno manual pelo operador, sempre auditado (SPEC-PAY-001 §6.7).</summary>
public sealed record AdminRefundCommand(Guid OrderId, long AmountCents, string Reason) : ICommand<PaymentDto>;

internal sealed class AdminRefundHandler(IPaymentsStore store, Refunds refunds, IAuditTrail audit) : ICommandHandler<AdminRefundCommand, PaymentDto>
{
    public async Task<Result<PaymentDto>> Handle(AdminRefundCommand request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Reason))
        {
            return Error.Validation("payments.reason_required", "Informe o motivo do estorno.");
        }

        var payment = await store.LatestForOrderAsync(request.OrderId, cancellationToken);
        if (payment is null)
        {
            return PaymentErrors.NotFound;
        }

        var done = await refunds.RefundAsync(payment, request.AmountCents, request.Reason.Trim(), cancellationToken);
        if (done.IsFailure)
        {
            return done.Error;
        }

        audit.Record(new AuditChange(payment.SellerId, "payment", payment.Id, "payment.refunded_manually", null, new Dictionary<string, string?>
        {
            ["amountCents"] = request.AmountCents.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["reason"] = request.Reason.Trim(),
        }));
        await store.SaveChangesAsync(cancellationToken);
        return PaymentMap.Dto(payment);
    }
}

/// <summary>Repasses (pagos pelo app, líquido da loja) e débitos de comissão (pagos na entrega). Só o dono (SPEC-PAY-001 §6.3).</summary>
public sealed record GetPayoutsQuery : IQuery<PayoutsDto>;

internal sealed class GetPayoutsHandler(IPaymentsStore store, ISellerContext context, ICurrentUser user, Mawi.Market.Modules.Sellers.Contracts.ISellerDirectory sellers) : IQueryHandler<GetPayoutsQuery, PayoutsDto>
{
    public async Task<Result<PayoutsDto>> Handle(GetPayoutsQuery request, CancellationToken cancellationToken)
    {
        if (context.SellerId is not { } sellerId || user.UserId is not { } accountId
            || await sellers.GetRoleAsync(sellerId, accountId, cancellationToken) is not (Mawi.Market.Modules.Sellers.Contracts.SellerRoleNames.Owner or Mawi.Market.Modules.Sellers.Contracts.SellerRoleNames.Finance))
        {
            return Error.Forbidden("payments.role_forbidden", "Só o dono e o financeiro veem os repasses.");
        }

        var payments = await store.ListSellerPaymentsAsync(cancellationToken);
        var debits = await store.ListSellerDebitsAsync(cancellationToken);
        var lines = payments.Where(p => p.ConfirmedAt is not null)
            .Select(p =>
            {
                var refundedSeller = p.Refunds.Sum(r => r.SellerPartCents);
                var refundedCommission = p.Refunds.Sum(r => r.CommissionPartCents);
                return new PayoutLineDto(p.OrderId, p.Method, p.AmountCents, p.CommissionCents - refundedCommission, p.SellerNetCents - refundedSeller, p.RefundedCents, p.ConfirmedAt!.Value);
            })
            .Concat(debits.Select(d => new PayoutLineDto(d.OrderId, "on_delivery", d.OrderTotalCents, d.AmountCents, -d.AmountCents, 0, d.CreatedAt)))
            .OrderByDescending(l => l.At)
            .ToList();
        return new PayoutsDto(lines.Where(l => l.Kind != "on_delivery").Sum(l => l.NetCents), debits.Where(d => d.SettledAt is null).Sum(d => d.AmountCents), lines);
    }
}

/// <summary>Pix vencido sem pagamento: consulta o PSP e cancela o pedido (RN-PAY-05).</summary>
public sealed record ProcessPaymentExpirationsCommand : ICommand<int>;

internal sealed class ProcessPaymentExpirationsHandler(IPaymentsStore store, Confirmation confirmation, ISellerContextSetter scope, IClock clock) : ICommandHandler<ProcessPaymentExpirationsCommand, int>
{
    public async Task<Result<int>> Handle(ProcessPaymentExpirationsCommand request, CancellationToken cancellationToken)
    {
        var count = 0;
        foreach (var charge in await store.ListPendingExpiredChargesAsync(clock.UtcNow, cancellationToken))
        {
            await confirmation.SyncCheckoutAsync(charge, cancellationToken);
            count++;
        }

        foreach (var payment in await store.ListPendingExpiredAsync(clock.UtcNow, cancellationToken))
        {
            await confirmation.SyncAsync(payment, cancellationToken);
            count++;
        }

        scope.Clear();
        return count;
    }
}

/// <summary>Implementação de <see cref="IOrderSettlement"/> para o pedido.</summary>
internal sealed class OrderSettlement(IPaymentsStore store, Refunds refunds, IOrderPayments orders, ISellerContextSetter scope, IEventBus bus, PaymentsOptions options, IClock clock) : IOrderSettlement
{
    public Task<int> CommissionBpsAsync(Guid sellerId, CancellationToken cancellationToken) => Task.FromResult(options.CommissionBps);

    // PSP simulado: toda loja aprovada recebe pelo app. Com o PSP real, exige subconta aprovada (RN-PAY-07).
    public Task<bool> AcceptsOnlineAsync(Guid sellerId, CancellationToken cancellationToken) => Task.FromResult(true);

    public async Task RefundAsync(Guid orderId, long amountCents, string reason, CancellationToken cancellationToken)
    {
        if (await store.LatestForOrderAsync(orderId, cancellationToken) is { Status: PaymentStatus.Captured or PaymentStatus.PartiallyRefunded } payment)
        {
            await refunds.RefundAsync(payment, amountCents, reason, cancellationToken);
        }
    }

    public async Task OrderDeliveredAsync(Guid orderId, CancellationToken cancellationToken)
    {
        var order = await orders.GetAsync(orderId, cancellationToken);
        if (order is null || order.PaymentMethod is PaymentMethodNames.Pix or PaymentMethodNames.Card || await store.DebitExistsAsync(orderId, cancellationToken))
        {
            return;
        }

        var now = clock.UtcNow;
        scope.SetSeller(order.SellerId);
        var debit = SellerDebit.ForOrder(order.SellerId, order.OrderId, order.Number, order.TotalCents, order.CommissionBps, now);
        store.Add(debit);
        bus.Publish(new SellerDebitRecordedIntegrationEvent(debit.Id, debit.OrderId, debit.SellerId, debit.OrderNumber, debit.OrderTotalCents, debit.AmountCents, now));
        await store.SaveChangesAsync(cancellationToken);
    }
}

/// <summary>Conciliação interna para o módulo finance (SPEC-FIN-001 RN-FIN-09).</summary>
internal sealed class PaymentsReconciliation(IPaymentsStore store) : IPaymentsReconciliation
{
    public async Task<PaymentsReconciliationTotals> GetSellerPeriodTotalsAsync(Guid sellerId, DateTimeOffset fromUtc, DateTimeOffset toUtc, CancellationToken cancellationToken)
    {
        var payments = await store.ListPaymentsBySellerAsync(sellerId, cancellationToken);
        var confirmedInPeriod = payments.Where(p => p.ConfirmedAt is { } at && at >= fromUtc && at < toUtc).ToList();
        var refundsInPeriod = payments
            .SelectMany(p => p.Refunds)
            .Where(r => r.At >= fromUtc && r.At < toUtc)
            .ToList();
        var debitsInPeriod = await store.ListDebitsBySellerInRangeAsync(sellerId, fromUtc, toUtc, cancellationToken);

        return new PaymentsReconciliationTotals(
            confirmedInPeriod.Sum(p => p.AmountCents),
            confirmedInPeriod.Sum(p => p.CommissionCents),
            confirmedInPeriod.Sum(p => p.SellerNetCents),
            refundsInPeriod.Sum(r => r.AmountCents),
            refundsInPeriod.Sum(r => r.CommissionPartCents),
            refundsInPeriod.Sum(r => r.SellerPartCents),
            debitsInPeriod.Sum(d => d.OrderTotalCents),
            debitsInPeriod.Sum(d => d.AmountCents),
            confirmedInPeriod.Count,
            refundsInPeriod.Count,
            debitsInPeriod.Count);
    }
}

/// <summary>Estorno acionado a partir de um chamado do módulo support (SPEC-SUP-001 RN-SUP-06).</summary>
internal sealed class PaymentRefunds(IPaymentsStore store, Refunds refunds) : IPaymentRefunds
{
    public async Task<Result<SupportRefundResult>> RefundForSupportAsync(Guid orderId, long amountCents, string reason, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(reason))
        {
            return Error.Validation("payments.reason_required", "Informe o motivo do estorno.");
        }

        var payment = await store.LatestForOrderAsync(orderId, cancellationToken);
        if (payment is null)
        {
            return PaymentErrors.NotFound;
        }

        if (payment.Status is not (PaymentStatus.Captured or PaymentStatus.PartiallyRefunded))
        {
            return PaymentErrors.NotPayable;
        }

        if (amountCents <= 0 || amountCents > payment.AmountCents - payment.RefundedCents)
        {
            return PaymentErrors.RefundTooBig;
        }

        var done = await refunds.RefundAsync(payment, amountCents, reason.Trim(), cancellationToken);
        if (done.IsFailure)
        {
            return done.Error;
        }

        var last = payment.Refunds[^1];
        return new SupportRefundResult(last.Id, last.AmountCents, last.SellerPartCents, last.CommissionPartCents, payment.RefundedCents);
    }
}
