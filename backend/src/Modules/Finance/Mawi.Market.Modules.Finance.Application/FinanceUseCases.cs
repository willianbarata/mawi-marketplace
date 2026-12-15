using System.Diagnostics.Metrics;
using System.Globalization;
using Microsoft.Extensions.Logging;
using Mawi.Market.Application.Abstractions;
using Mawi.Market.Application.Events;
using Mawi.Market.Application.Messaging;
using Mawi.Market.Modules.Audit.Contracts;
using Mawi.Market.Modules.Finance.Contracts;
using Mawi.Market.Modules.Finance.Domain;
using Mawi.Market.Modules.Payments.Contracts;
using Mawi.Market.Modules.Sellers.Contracts;
using Mawi.Market.SharedKernel.Results;
using Mawi.Market.SharedKernel.Time;

namespace Mawi.Market.Modules.Finance.Application;

public sealed class FinanceOptions
{
    public const string Section = "Finance";

    /// <summary>Limite em centavos acima do qual ajuste manual exige aprovação de um segundo operador (RN-FIN-01). Padrão: R$ 50,00.</summary>
    public long DualApprovalThresholdCents { get; set; } = 5_000;

    /// <summary>"simulated" até escolha do provedor fiscal de NFS-e (docs/03 §4).</summary>
    public string InvoiceProvider { get; set; } = "simulated";
}

public sealed record InvoiceIssueRequest(Guid SellerId, string SellerTradeName, string YearMonth, long CommissionBaseCents);

public sealed record InvoiceIssueResult(string Provider, string InvoiceNumber, string VerificationCode, string? PdfUrl);

/// <summary>Porta do provedor fiscal de NFS-e da comissão (SPEC-FIN-001 §6.2, docs/03 §4).</summary>
public interface IInvoiceIssuer
{
    string ProviderName { get; }

    Task<InvoiceIssueResult> IssueAsync(InvoiceIssueRequest request, CancellationToken cancellationToken);
}

public interface IFinanceStore
{
    Task<bool> LedgerExistsBySourceKeyAsync(string sourceKey, CancellationToken cancellationToken);

    Task<IReadOnlyList<LedgerEntry>> ListSellerEntriesAsync(string yearMonth, CancellationToken cancellationToken);

    Task<IReadOnlyList<LedgerEntry>> ListEntriesBySellerAndMonthAsync(Guid sellerId, string yearMonth, CancellationToken cancellationToken);

    Task<IReadOnlyList<OnDeliveryDebitControl>> ListSellerOpenDebitsAsync(CancellationToken cancellationToken);

    Task<bool> DebitControlExistsAsync(Guid sourceDebitId, CancellationToken cancellationToken);

    Task<OnDeliveryDebitControl?> GetDebitControlOfAnyAsync(Guid debitId, CancellationToken cancellationToken);

    Task<IReadOnlyList<OnDeliveryDebitControl>> ListAdminDebitsAsync(Guid? sellerId, bool onlyOpen, int take, CancellationToken cancellationToken);

    Task<ManualAdjustment?> GetAdjustmentOfAnyAsync(Guid adjustmentId, CancellationToken cancellationToken);

    Task<IReadOnlyList<ManualAdjustment>> ListAdminAdjustmentsAsync(AdjustmentStatus? status, Guid? sellerId, int take, CancellationToken cancellationToken);

    Task<CommissionInvoice?> GetInvoiceAsync(Guid sellerId, string yearMonth, CancellationToken cancellationToken);

    Task<IReadOnlyList<CommissionInvoice>> ListSellerInvoicesAsync(CancellationToken cancellationToken);

    void Add(LedgerEntry entry);

    void Add(OnDeliveryDebitControl debit);

    void Add(ManualAdjustment adjustment);

    void Add(CommissionInvoice invoice);

    Task SaveChangesAsync(CancellationToken cancellationToken);
}

public sealed record LedgerEntryDto(
    Guid Id,
    Guid? OrderId,
    int? OrderNumber,
    string Kind,
    string? PaymentMethod,
    string YearMonth,
    long GrossCents,
    long CommissionCents,
    long ProcessingFeeCents,
    long DiscountCents,
    long NetCents,
    string Description,
    DateTimeOffset OccurredAt);

public sealed record StatementSummaryDto(
    long GrossCents,
    long RefundedGrossCents,
    long CommissionCents,
    long ProcessingFeeCents,
    long DiscountCents,
    long AdjustmentsNetCents,
    long OnlineNetCents,
    long OnDeliveryCommissionCents,
    long NetCents,
    long OpenDebitCents,
    long CommissionNetForInvoiceCents);

public sealed record CommissionInvoiceDto(
    Guid Id,
    Guid SellerId,
    string YearMonth,
    long CommissionBaseCents,
    string Status,
    string Provider,
    string InvoiceNumber,
    string VerificationCode,
    string? PdfUrl,
    DateTimeOffset IssuedAt);

public sealed record DebitControlDto(
    Guid Id,
    Guid SellerId,
    Guid OrderId,
    int OrderNumber,
    long OrderTotalCents,
    long AmountCents,
    string Status,
    string? SettlementReference,
    DateTimeOffset? SettledAt,
    DateTimeOffset RecordedAt);

public sealed record SellerStatementDto(
    string YearMonth,
    StatementSummaryDto Summary,
    CommissionInvoiceDto? Invoice,
    IReadOnlyList<DebitControlDto> OpenDebits,
    IReadOnlyList<LedgerEntryDto> Entries);

public sealed record CsvExportDto(string FileName, byte[] Content);

public sealed record ManualAdjustmentDto(
    Guid Id,
    Guid SellerId,
    string Kind,
    bool AppliesToCommission,
    long AmountCents,
    string Reason,
    string YearMonth,
    string Status,
    bool RequiresSecondApproval,
    Guid RequestedBy,
    DateTimeOffset RequestedAt,
    Guid? ReviewedBy,
    DateTimeOffset? ReviewedAt,
    string? ReviewNote,
    Guid? LedgerEntryId);

public sealed record ReconciliationDto(
    Guid SellerId,
    string YearMonth,
    long LedgerOnlineNetCents,
    long PaymentsOnlineNetCents,
    long DeltaOnlineNetCents,
    long LedgerCommissionCents,
    long PaymentsCommissionCents,
    long DeltaCommissionCents,
    bool IsBalanced,
    int PaymentCount,
    int RefundCount,
    int DebitCount);

internal static class FinanceMetrics
{
    public static readonly Meter Meter = new("Mawi.Market.Finance");
    public static readonly Counter<long> LedgerEntries = Meter.CreateCounter<long>("mawi.finance.ledger_entries");
    public static readonly Counter<long> Adjustments = Meter.CreateCounter<long>("mawi.finance.adjustments");
    public static readonly Counter<long> Invoices = Meter.CreateCounter<long>("mawi.finance.invoices");
    public static readonly Counter<long> ReconciliationMismatches = Meter.CreateCounter<long>("mawi.finance.reconciliation_mismatches");
}

internal static class FinanceMap
{
    public static string EntryKind(LedgerEntryKind kind) => kind switch
    {
        LedgerEntryKind.OrderPayment => "order_payment",
        LedgerEntryKind.OrderRefund => "order_refund",
        LedgerEntryKind.OnDeliveryDebit => "on_delivery_debit",
        LedgerEntryKind.ManualCredit => "manual_credit",
        _ => "manual_debit",
    };

    public static string DebitStatus(DebitStatus status) => status == Domain.DebitStatus.Open ? "open" : "settled";

    public static AdjustmentKind? ParseAdjustmentKind(string? raw) => raw?.Trim().ToLowerInvariant() switch
    {
        "credit" => AdjustmentKind.Credit,
        "debit" => AdjustmentKind.Debit,
        _ => null,
    };

    public static AdjustmentStatus? ParseAdjustmentStatus(string? raw) => raw?.Trim().ToLowerInvariant() switch
    {
        "pending_approval" => AdjustmentStatus.PendingApproval,
        "approved" => AdjustmentStatus.Approved,
        "rejected" => AdjustmentStatus.Rejected,
        _ => null,
    };

    public static string AdjustmentKindName(AdjustmentKind kind) => kind == AdjustmentKind.Credit ? "credit" : "debit";

    public static string AdjustmentStatusName(AdjustmentStatus status) => status switch
    {
        AdjustmentStatus.PendingApproval => "pending_approval",
        AdjustmentStatus.Approved => "approved",
        _ => "rejected",
    };

    public static LedgerEntryDto Entry(LedgerEntry e) => new(
        e.Id,
        e.OrderId,
        e.OrderNumber,
        EntryKind(e.Kind),
        e.PaymentMethod,
        e.YearMonth,
        e.GrossCents,
        e.CommissionCents,
        e.ProcessingFeeCents,
        e.DiscountCents,
        e.NetCents,
        e.Description,
        e.OccurredAt);

    public static StatementSummaryDto Summary(StatementSummary s) => new(
        s.GrossCents,
        s.RefundedGrossCents,
        s.CommissionCents,
        s.ProcessingFeeCents,
        s.DiscountCents,
        s.AdjustmentsNetCents,
        s.OnlineNetCents,
        s.OnDeliveryCommissionCents,
        s.NetCents,
        s.OpenDebitCents,
        s.CommissionNetForInvoiceCents);

    public static CommissionInvoiceDto Invoice(CommissionInvoice i) => new(
        i.Id,
        i.SellerId,
        i.YearMonth,
        i.CommissionBaseCents,
        i.Status == InvoiceStatus.Issued ? "issued" : "cancelled",
        i.Provider,
        i.InvoiceNumber,
        i.VerificationCode,
        i.PdfUrl,
        i.IssuedAt);

    public static DebitControlDto Debit(OnDeliveryDebitControl d) => new(
        d.Id,
        d.SellerId,
        d.OrderId,
        d.OrderNumber,
        d.OrderTotalCents,
        d.AmountCents,
        DebitStatus(d.Status),
        d.SettlementReference,
        d.SettledAt,
        d.RecordedAt);

    public static ManualAdjustmentDto Adjustment(ManualAdjustment a) => new(
        a.Id,
        a.SellerId,
        AdjustmentKindName(a.Kind),
        a.AppliesToCommission,
        a.AmountCents,
        a.Reason,
        a.YearMonth,
        AdjustmentStatusName(a.Status),
        a.RequiresSecondApproval,
        a.RequestedBy,
        a.RequestedAt,
        a.ReviewedBy,
        a.ReviewedAt,
        a.ReviewNote,
        a.LedgerEntryId);

    public static bool CanViewSellerFinance(string? role) => role is SellerRoleNames.Owner or SellerRoleNames.Finance;
}

// ---------- Eventos do Payments → Livro-razão (Outbox) ----------

internal sealed class RecordPaymentOnConfirmedHandler(IFinanceStore store, ISellerContextSetter scope, IClock clock)
    : IIntegrationEventHandler<PaymentConfirmedIntegrationEvent>
{
    public async Task Handle(PaymentConfirmedIntegrationEvent e, CancellationToken cancellationToken)
    {
        var sourceKey = $"payment:{e.PaymentId:N}";
        if (await store.LedgerExistsBySourceKeyAsync(sourceKey, cancellationToken))
        {
            return;
        }

        var occurredAt = e.ConfirmedAt == default ? clock.UtcNow : e.ConfirmedAt;
        var sellerNet = e.SellerNetCents == 0 && e.CommissionCents == 0 ? e.AmountCents : e.SellerNetCents;
        scope.SetSeller(e.StoreId);
        store.Add(LedgerEntry.ForPayment(
            e.StoreId,
            e.PaymentId,
            e.OrderId,
            e.OrderNumber,
            string.IsNullOrWhiteSpace(e.Method) ? "pix" : e.Method,
            e.AmountCents,
            e.CommissionCents,
            processingFeeCents: 0,
            sellerNet,
            occurredAt));
        await store.SaveChangesAsync(cancellationToken);
        FinanceMetrics.LedgerEntries.Add(1, new KeyValuePair<string, object?>("kind", "order_payment"));
    }
}

internal sealed class RecordRefundOnCompletedHandler(IFinanceStore store, ISellerContextSetter scope, IClock clock)
    : IIntegrationEventHandler<RefundCompletedIntegrationEvent>
{
    public async Task Handle(RefundCompletedIntegrationEvent e, CancellationToken cancellationToken)
    {
        var sourceKey = $"refund:{e.RefundId:N}";
        if (await store.LedgerExistsBySourceKeyAsync(sourceKey, cancellationToken))
        {
            return;
        }

        var occurredAt = e.RefundedAt == default ? clock.UtcNow : e.RefundedAt;
        var sellerPart = e.SellerPartCents == 0 && e.CommissionPartCents == 0 ? e.AmountCents : e.SellerPartCents;
        scope.SetSeller(e.StoreId);
        store.Add(LedgerEntry.ForRefund(
            e.StoreId,
            e.RefundId,
            e.OrderId,
            e.AmountCents,
            sellerPart,
            e.CommissionPartCents,
            e.Reason,
            occurredAt));
        await store.SaveChangesAsync(cancellationToken);
        FinanceMetrics.LedgerEntries.Add(1, new KeyValuePair<string, object?>("kind", "order_refund"));
    }
}

internal sealed class RecordDebitOnDeliveryHandler(IFinanceStore store, ISellerContextSetter scope, IClock clock)
    : IIntegrationEventHandler<SellerDebitRecordedIntegrationEvent>
{
    public async Task Handle(SellerDebitRecordedIntegrationEvent e, CancellationToken cancellationToken)
    {
        var sourceKey = $"cod_debit:{e.DebitId:N}";
        var hasLedger = await store.LedgerExistsBySourceKeyAsync(sourceKey, cancellationToken);
        var hasControl = await store.DebitControlExistsAsync(e.DebitId, cancellationToken);
        if (hasLedger && hasControl)
        {
            return;
        }

        var occurredAt = e.RecordedAt == default ? clock.UtcNow : e.RecordedAt;
        scope.SetSeller(e.StoreId);
        if (!hasLedger)
        {
            store.Add(LedgerEntry.ForOnDeliveryDebit(
                e.StoreId,
                e.DebitId,
                e.OrderId,
                e.OrderNumber,
                e.OrderTotalCents,
                e.CommissionCents,
                occurredAt));
        }

        if (!hasControl)
        {
            store.Add(OnDeliveryDebitControl.Open(
                e.StoreId,
                e.DebitId,
                e.OrderId,
                e.OrderNumber,
                e.OrderTotalCents,
                e.CommissionCents,
                occurredAt));
        }

        await store.SaveChangesAsync(cancellationToken);
        if (!hasLedger)
        {
            FinanceMetrics.LedgerEntries.Add(1, new KeyValuePair<string, object?>("kind", "on_delivery_debit"));
        }
    }
}

// ---------- Consultas da Loja (Portal do Parceiro) ----------

public sealed record GetSellerStatementQuery(string? YearMonth) : IQuery<SellerStatementDto>;

internal sealed class GetSellerStatementHandler(
    IFinanceStore store,
    ISellerDirectory sellers,
    ISellerContext context,
    ICurrentUser user,
    IClock clock) : IQueryHandler<GetSellerStatementQuery, SellerStatementDto>
{
    public async Task<Result<SellerStatementDto>> Handle(GetSellerStatementQuery request, CancellationToken cancellationToken)
    {
        var sellerId = context.RequireSellerId();
        var role = await sellers.GetRoleAsync(sellerId, user.UserId!.Value, cancellationToken);
        if (!FinanceMap.CanViewSellerFinance(role))
        {
            return FinanceErrors.RoleForbidden;
        }

        var period = FinancePeriod.ParseRange(request.YearMonth, clock.UtcNow);
        if (period.IsFailure)
        {
            return period.Error;
        }

        var month = period.Value.Normalized;
        var entries = await store.ListSellerEntriesAsync(month, cancellationToken);
        var openDebits = await store.ListSellerOpenDebitsAsync(cancellationToken);
        var invoice = await store.GetInvoiceAsync(sellerId, month, cancellationToken);
        var summary = StatementSummary.Compute(entries, openDebits.Sum(d => d.AmountCents));

        return new SellerStatementDto(
            month,
            FinanceMap.Summary(summary),
            invoice is null ? null : FinanceMap.Invoice(invoice),
            openDebits.Select(FinanceMap.Debit).ToList(),
            entries.Select(FinanceMap.Entry).ToList());
    }
}

public sealed record ExportSellerStatementCsvQuery(string? YearMonth) : IQuery<CsvExportDto>;

internal sealed class ExportSellerStatementCsvHandler(
    IFinanceStore store,
    ISellerDirectory sellers,
    ISellerContext context,
    ICurrentUser user,
    IClock clock) : IQueryHandler<ExportSellerStatementCsvQuery, CsvExportDto>
{
    public async Task<Result<CsvExportDto>> Handle(ExportSellerStatementCsvQuery request, CancellationToken cancellationToken)
    {
        var sellerId = context.RequireSellerId();
        var role = await sellers.GetRoleAsync(sellerId, user.UserId!.Value, cancellationToken);
        if (!FinanceMap.CanViewSellerFinance(role))
        {
            return FinanceErrors.RoleForbidden;
        }

        var period = FinancePeriod.ParseRange(request.YearMonth, clock.UtcNow);
        if (period.IsFailure)
        {
            return period.Error;
        }

        var month = period.Value.Normalized;
        var entries = await store.ListSellerEntriesAsync(month, cancellationToken);
        var openDebits = await store.ListSellerOpenDebitsAsync(cancellationToken);
        var summary = StatementSummary.Compute(entries, openDebits.Sum(d => d.AmountCents));
        var bytes = FinanceCsvExporter.Build(month, entries, summary);
        return new CsvExportDto($"extrato-mawi-{month}.csv", bytes);
    }
}

public sealed record ListSellerInvoicesQuery : IQuery<IReadOnlyList<CommissionInvoiceDto>>;

internal sealed class ListSellerInvoicesHandler(
    IFinanceStore store,
    ISellerDirectory sellers,
    ISellerContext context,
    ICurrentUser user) : IQueryHandler<ListSellerInvoicesQuery, IReadOnlyList<CommissionInvoiceDto>>
{
    public async Task<Result<IReadOnlyList<CommissionInvoiceDto>>> Handle(ListSellerInvoicesQuery request, CancellationToken cancellationToken)
    {
        var sellerId = context.RequireSellerId();
        var role = await sellers.GetRoleAsync(sellerId, user.UserId!.Value, cancellationToken);
        if (!FinanceMap.CanViewSellerFinance(role))
        {
            return FinanceErrors.RoleForbidden;
        }

        var invoices = await store.ListSellerInvoicesAsync(cancellationToken);
        return invoices.Select(FinanceMap.Invoice).ToList();
    }
}

// ---------- Backoffice Financeiro ----------

public sealed record ListAdminAdjustmentsQuery(string? Status, Guid? SellerId) : IQuery<IReadOnlyList<ManualAdjustmentDto>>;

internal sealed class ListAdminAdjustmentsHandler(IFinanceStore store)
    : IQueryHandler<ListAdminAdjustmentsQuery, IReadOnlyList<ManualAdjustmentDto>>
{
    public async Task<Result<IReadOnlyList<ManualAdjustmentDto>>> Handle(ListAdminAdjustmentsQuery request, CancellationToken cancellationToken)
    {
        AdjustmentStatus? filter = null;
        if (!string.IsNullOrWhiteSpace(request.Status))
        {
            filter = FinanceMap.ParseAdjustmentStatus(request.Status);
            if (filter is null)
            {
                return Error.Validation("finance.invalid_status", "Status de ajuste inválido.");
            }
        }

        var list = await store.ListAdminAdjustmentsAsync(filter, request.SellerId, 100, cancellationToken);
        return list.Select(FinanceMap.Adjustment).ToList();
    }
}

public sealed record RequestManualAdjustmentCommand(
    Guid SellerId,
    string Kind,
    bool AppliesToCommission,
    long AmountCents,
    string Reason,
    string? YearMonth) : ICommand<ManualAdjustmentDto>;

internal sealed class RequestManualAdjustmentHandler(
    IFinanceStore store,
    ISellerContextSetter scope,
    IAuditTrail audit,
    ICurrentUser user,
    FinanceOptions options,
    IClock clock) : ICommandHandler<RequestManualAdjustmentCommand, ManualAdjustmentDto>
{
    public async Task<Result<ManualAdjustmentDto>> Handle(RequestManualAdjustmentCommand request, CancellationToken cancellationToken)
    {
        if (FinanceMap.ParseAdjustmentKind(request.Kind) is not { } kind)
        {
            return FinanceErrors.InvalidKind;
        }

        var now = clock.UtcNow;
        var period = FinancePeriod.ParseRange(request.YearMonth, now);
        if (period.IsFailure)
        {
            return period.Error;
        }

        var actorId = user.UserId!.Value;
        var created = ManualAdjustment.Request(
            request.SellerId,
            kind,
            request.AppliesToCommission,
            request.AmountCents,
            request.Reason,
            period.Value.Normalized,
            actorId,
            options.DualApprovalThresholdCents,
            now);
        if (created.IsFailure)
        {
            return created.Error;
        }

        var adjustment = created.Value;
        scope.SetSeller(adjustment.SellerId);
        store.Add(adjustment);

        if (adjustment.Status == AdjustmentStatus.Approved)
        {
            var entry = LedgerEntry.ForManualAdjustment(adjustment, now);
            store.Add(entry);
            adjustment.LinkLedgerEntry(entry.Id);
            FinanceMetrics.LedgerEntries.Add(1, new KeyValuePair<string, object?>("kind", FinanceMap.EntryKind(entry.Kind)));
        }

        audit.Record(new AuditChange(
            adjustment.SellerId,
            "manual_adjustment",
            adjustment.Id,
            adjustment.Status == AdjustmentStatus.Approved ? "finance.adjustment_approved_auto" : "finance.adjustment_requested",
            After: new Dictionary<string, string?>
            {
                ["kind"] = FinanceMap.AdjustmentKindName(adjustment.Kind),
                ["amountCents"] = adjustment.AmountCents.ToString(CultureInfo.InvariantCulture),
                ["yearMonth"] = adjustment.YearMonth,
                ["reason"] = adjustment.Reason,
                ["status"] = FinanceMap.AdjustmentStatusName(adjustment.Status),
            }));

        await store.SaveChangesAsync(cancellationToken);
        FinanceMetrics.Adjustments.Add(1, new KeyValuePair<string, object?>("status", FinanceMap.AdjustmentStatusName(adjustment.Status)));
        return FinanceMap.Adjustment(adjustment);
    }
}

public sealed record ReviewManualAdjustmentCommand(Guid AdjustmentId, bool Approve, string? Note) : ICommand<ManualAdjustmentDto>;

internal sealed class ReviewManualAdjustmentHandler(
    IFinanceStore store,
    ISellerContextSetter scope,
    IAuditTrail audit,
    ICurrentUser user,
    IClock clock) : ICommandHandler<ReviewManualAdjustmentCommand, ManualAdjustmentDto>
{
    public async Task<Result<ManualAdjustmentDto>> Handle(ReviewManualAdjustmentCommand request, CancellationToken cancellationToken)
    {
        var adjustment = await store.GetAdjustmentOfAnyAsync(request.AdjustmentId, cancellationToken);
        if (adjustment is null)
        {
            return FinanceErrors.NotFound;
        }

        var now = clock.UtcNow;
        var reviewed = adjustment.Review(user.UserId!.Value, request.Approve, request.Note, now);
        if (reviewed.IsFailure)
        {
            return reviewed.Error;
        }

        scope.SetSeller(adjustment.SellerId);
        if (adjustment.Status == AdjustmentStatus.Approved)
        {
            var entry = LedgerEntry.ForManualAdjustment(adjustment, now);
            store.Add(entry);
            adjustment.LinkLedgerEntry(entry.Id);
            FinanceMetrics.LedgerEntries.Add(1, new KeyValuePair<string, object?>("kind", FinanceMap.EntryKind(entry.Kind)));
        }

        audit.Record(new AuditChange(
            adjustment.SellerId,
            "manual_adjustment",
            adjustment.Id,
            request.Approve ? "finance.adjustment_approved" : "finance.adjustment_rejected",
            After: new Dictionary<string, string?>
            {
                ["amountCents"] = adjustment.AmountCents.ToString(CultureInfo.InvariantCulture),
                ["note"] = adjustment.ReviewNote,
            }));

        await store.SaveChangesAsync(cancellationToken);
        FinanceMetrics.Adjustments.Add(1, new KeyValuePair<string, object?>("status", FinanceMap.AdjustmentStatusName(adjustment.Status)));
        return FinanceMap.Adjustment(adjustment);
    }
}

public sealed record ListAdminDebitsQuery(Guid? SellerId, bool OnlyOpen = true) : IQuery<IReadOnlyList<DebitControlDto>>;

internal sealed class ListAdminDebitsHandler(IFinanceStore store)
    : IQueryHandler<ListAdminDebitsQuery, IReadOnlyList<DebitControlDto>>
{
    public async Task<Result<IReadOnlyList<DebitControlDto>>> Handle(ListAdminDebitsQuery request, CancellationToken cancellationToken) =>
        (await store.ListAdminDebitsAsync(request.SellerId, request.OnlyOpen, 100, cancellationToken)).Select(FinanceMap.Debit).ToList();
}

public sealed record SettleSellerDebitCommand(Guid DebitId, string Reference) : ICommand<DebitControlDto>;

internal sealed class SettleSellerDebitHandler(
    IFinanceStore store,
    ISellerContextSetter scope,
    IAuditTrail audit,
    ICurrentUser user,
    IClock clock) : ICommandHandler<SettleSellerDebitCommand, DebitControlDto>
{
    public async Task<Result<DebitControlDto>> Handle(SettleSellerDebitCommand request, CancellationToken cancellationToken)
    {
        var debit = await store.GetDebitControlOfAnyAsync(request.DebitId, cancellationToken);
        if (debit is null)
        {
            return FinanceErrors.NotFound;
        }

        var settled = debit.Settle(user.UserId!.Value, request.Reference, clock.UtcNow);
        if (settled.IsFailure)
        {
            return settled.Error;
        }

        scope.SetSeller(debit.SellerId);
        audit.Record(new AuditChange(
            debit.SellerId,
            "on_delivery_debit",
            debit.Id,
            "finance.debit_settled",
            After: new Dictionary<string, string?>
            {
                ["amountCents"] = debit.AmountCents.ToString(CultureInfo.InvariantCulture),
                ["reference"] = debit.SettlementReference,
            }));

        await store.SaveChangesAsync(cancellationToken);
        return FinanceMap.Debit(debit);
    }
}

public sealed record IssueCommissionInvoiceCommand(Guid SellerId, string? YearMonth) : ICommand<CommissionInvoiceDto>;

internal sealed class IssueCommissionInvoiceHandler(
    IFinanceStore store,
    ISellerDirectory sellers,
    IInvoiceIssuer issuer,
    ISellerContextSetter scope,
    IEventBus bus,
    IAuditTrail audit,
    ICurrentUser user,
    IClock clock) : ICommandHandler<IssueCommissionInvoiceCommand, CommissionInvoiceDto>
{
    public async Task<Result<CommissionInvoiceDto>> Handle(IssueCommissionInvoiceCommand request, CancellationToken cancellationToken)
    {
        var now = clock.UtcNow;
        var period = FinancePeriod.ParseRange(request.YearMonth, now);
        if (period.IsFailure)
        {
            return period.Error;
        }

        var month = period.Value.Normalized;
        var existing = await store.GetInvoiceAsync(request.SellerId, month, cancellationToken);
        if (existing is not null)
        {
            return FinanceMap.Invoice(existing);
        }

        var entries = await store.ListEntriesBySellerAndMonthAsync(request.SellerId, month, cancellationToken);
        var summary = StatementSummary.Compute(entries, 0);
        if (summary.CommissionNetForInvoiceCents <= 0)
        {
            return FinanceErrors.NothingToInvoice;
        }

        var sellerInfo = await sellers.FindVisibleAsync(request.SellerId, cancellationToken);
        var issued = await issuer.IssueAsync(
            new InvoiceIssueRequest(request.SellerId, sellerInfo?.TradeName ?? request.SellerId.ToString("N"), month, summary.CommissionNetForInvoiceCents),
            cancellationToken);

        scope.SetSeller(request.SellerId);
        var invoice = CommissionInvoice.Issue(
            request.SellerId,
            month,
            summary.CommissionNetForInvoiceCents,
            issued.Provider,
            issued.InvoiceNumber,
            issued.VerificationCode,
            issued.PdfUrl,
            user.UserId!.Value,
            now);
        store.Add(invoice);
        bus.Publish(new CommissionInvoiceIssuedIntegrationEvent(invoice.Id, invoice.SellerId, invoice.YearMonth, invoice.CommissionBaseCents, invoice.InvoiceNumber));
        audit.Record(new AuditChange(
            invoice.SellerId,
            "commission_invoice",
            invoice.Id,
            "finance.invoice_issued",
            After: new Dictionary<string, string?>
            {
                ["yearMonth"] = invoice.YearMonth,
                ["commissionBaseCents"] = invoice.CommissionBaseCents.ToString(CultureInfo.InvariantCulture),
                ["invoiceNumber"] = invoice.InvoiceNumber,
                ["provider"] = invoice.Provider,
            }));

        await store.SaveChangesAsync(cancellationToken);
        FinanceMetrics.Invoices.Add(1, new KeyValuePair<string, object?>("provider", invoice.Provider));
        return FinanceMap.Invoice(invoice);
    }
}

public sealed record ReconcileMonthQuery(Guid SellerId, string? YearMonth) : IQuery<ReconciliationDto>;

internal sealed class ReconcileMonthHandler(
    IFinanceStore store,
    IPaymentsReconciliation payments,
    IClock clock,
    ILogger<ReconcileMonthHandler> logger) : IQueryHandler<ReconcileMonthQuery, ReconciliationDto>
{
    public async Task<Result<ReconciliationDto>> Handle(ReconcileMonthQuery request, CancellationToken cancellationToken)
    {
        var period = FinancePeriod.ParseRange(request.YearMonth, clock.UtcNow);
        if (period.IsFailure)
        {
            return period.Error;
        }

        var (month, fromUtc, toUtc) = period.Value;
        var entries = await store.ListEntriesBySellerAndMonthAsync(request.SellerId, month, cancellationToken);
        var paymentBacked = entries.Where(e => e.Kind is LedgerEntryKind.OrderPayment or LedgerEntryKind.OrderRefund or LedgerEntryKind.OnDeliveryDebit).ToList();
        var ledgerOnlineNet = paymentBacked.Where(e => e.Kind is LedgerEntryKind.OrderPayment or LedgerEntryKind.OrderRefund).Sum(e => e.NetCents);
        var ledgerCommission = paymentBacked.Sum(e => e.CommissionCents);

        var payTotals = await payments.GetSellerPeriodTotalsAsync(request.SellerId, fromUtc, toUtc, cancellationToken);
        var paymentsOnlineNet = payTotals.OnlineNetCents - payTotals.RefundedSellerCents;
        var paymentsCommission = payTotals.OnlineCommissionCents + payTotals.OnDeliveryCommissionCents - payTotals.RefundedCommissionCents;

        var deltaOnlineNet = ledgerOnlineNet - paymentsOnlineNet;
        var deltaCommission = ledgerCommission - paymentsCommission;
        var isBalanced = deltaOnlineNet == 0 && deltaCommission == 0;
        if (!isBalanced)
        {
            FinanceMetrics.ReconciliationMismatches.Add(1);
            logger.LogWarning(
                "Divergência de conciliação financeira para loja {SellerId} na competência {Month}: deltaOnlineNet={DeltaNet}, deltaCommission={DeltaComm}",
                request.SellerId,
                month,
                deltaOnlineNet,
                deltaCommission);
        }

        return new ReconciliationDto(
            request.SellerId,
            month,
            ledgerOnlineNet,
            paymentsOnlineNet,
            deltaOnlineNet,
            ledgerCommission,
            paymentsCommission,
            deltaCommission,
            isBalanced,
            payTotals.PaymentCount,
            payTotals.RefundCount,
            payTotals.DebitCount);
    }
}
