using System.Globalization;
using System.Text;
using Mawi.Market.SharedKernel.Domain;
using Mawi.Market.SharedKernel.Results;

namespace Mawi.Market.Modules.Finance.Domain;

public static class FinanceErrors
{
    public static readonly Error RoleForbidden = Error.Forbidden("finance.role_forbidden", "Só o dono e o financeiro da loja acessam o extrato.");
    public static readonly Error InvalidMonth = Error.Validation("finance.invalid_month", "Informe a competência no formato AAAA-MM (ex.: 2026-12).");
    public static readonly Error InvalidAmount = Error.Validation("finance.invalid_amount", "O valor do ajuste deve ser maior que zero.");
    public static readonly Error InvalidKind = Error.Validation("finance.invalid_kind", "Tipo de ajuste inválido. Use credit ou debit.");
    public static readonly Error ReasonRequired = Error.Validation("finance.reason_required", "Informe um motivo com pelo menos 5 caracteres.");
    public static readonly Error ReasonTooLong = Error.Validation("finance.reason_too_long", "O motivo deve ter no máximo 300 caracteres.");
    public static readonly Error NotFound = Error.NotFound("finance.not_found", "Registro financeiro não encontrado.");
    public static readonly Error AlreadyReviewed = Error.Conflict("finance.already_reviewed", "Este ajuste manual já foi analisado.");
    public static readonly Error SelfApprovalForbidden = Error.Forbidden("finance.self_approval_forbidden", "Ajustes acima do limite exigem aprovação de um segundo operador.");
    public static readonly Error AlreadySettled = Error.Conflict("finance.already_settled", "Este débito já foi quitado.");
    public static readonly Error ReferenceRequired = Error.Validation("finance.reference_required", "Informe a referência da quitação (ex.: repasse ou fatura).");
    public static readonly Error NothingToInvoice = Error.Conflict("finance.nothing_to_invoice", "Não há comissão líquida positiva para emitir NFS-e nesta competência.");
}

/// <summary>Fuso fixo de Brasília (UTC-3, sem horário de verão desde 2019) para apuração mensal consistente.</summary>
public static class FinancePeriod
{
    public static readonly TimeSpan BrasiliaOffset = TimeSpan.FromHours(-3);

    public static string FromTimestamp(DateTimeOffset timestamp)
    {
        var local = timestamp.ToOffset(BrasiliaOffset);
        return $"{local.Year:D4}-{local.Month:D2}";
    }

    public static Result<(string Normalized, DateTimeOffset FromUtc, DateTimeOffset ToUtc)> ParseRange(string? raw, DateTimeOffset fallbackNow)
    {
        var input = string.IsNullOrWhiteSpace(raw) ? FromTimestamp(fallbackNow) : raw.Trim();
        if (input.Length != 7 || input[4] != '-'
            || !int.TryParse(input[..4], NumberStyles.None, CultureInfo.InvariantCulture, out var year)
            || !int.TryParse(input[5..7], NumberStyles.None, CultureInfo.InvariantCulture, out var month)
            || year is < 2020 or > 2100
            || month is < 1 or > 12)
        {
            return FinanceErrors.InvalidMonth;
        }

        var startLocal = new DateTimeOffset(year, month, 1, 0, 0, 0, BrasiliaOffset);
        var endLocal = startLocal.AddMonths(1);
        return ($"{year:D4}-{month:D2}", startLocal.ToUniversalTime(), endLocal.ToUniversalTime());
    }
}

public enum LedgerEntryKind
{
    OrderPayment = 0,
    OrderRefund = 1,
    OnDeliveryDebit = 2,
    ManualCredit = 3,
    ManualDebit = 4,
}

public enum DebitStatus
{
    Open = 0,
    Settled = 1,
}

public enum AdjustmentKind
{
    Credit = 0,
    Debit = 1,
}

public enum AdjustmentStatus
{
    PendingApproval = 0,
    Approved = 1,
    Rejected = 2,
}

public enum InvoiceStatus
{
    Issued = 0,
    Cancelled = 1,
}

/// <summary>Lançamento imutável no livro-razão da loja (SPEC-FIN-001 RN-FIN-02/03/04). Valores em centavos.</summary>
public sealed class LedgerEntry : AggregateRoot<Guid>, IOwnedBySeller
{
    private LedgerEntry()
    {
    }

    private LedgerEntry(Guid id)
        : base(id)
    {
    }

    public Guid SellerId { get; private set; }

    public Guid? OrderId { get; private set; }

    public int? OrderNumber { get; private set; }

    public LedgerEntryKind Kind { get; private set; }

    public string? PaymentMethod { get; private set; }

    public string SourceKey { get; private set; } = string.Empty;

    public string YearMonth { get; private set; } = string.Empty;

    public long GrossCents { get; private set; }

    public long CommissionCents { get; private set; }

    public long ProcessingFeeCents { get; private set; }

    public long DiscountCents { get; private set; }

    public long NetCents { get; private set; }

    public string Description { get; private set; } = string.Empty;

    public DateTimeOffset OccurredAt { get; private set; }

    public static LedgerEntry ForPayment(
        Guid sellerId,
        Guid paymentId,
        Guid orderId,
        int orderNumber,
        string method,
        long grossCents,
        long commissionCents,
        long processingFeeCents,
        long sellerNetCents,
        DateTimeOffset occurredAt) => new(Ids.New())
    {
        SellerId = sellerId,
        OrderId = orderId,
        OrderNumber = orderNumber > 0 ? orderNumber : null,
        Kind = LedgerEntryKind.OrderPayment,
        PaymentMethod = method,
        SourceKey = $"payment:{paymentId:N}",
        YearMonth = FinancePeriod.FromTimestamp(occurredAt),
        GrossCents = grossCents,
        CommissionCents = commissionCents,
        ProcessingFeeCents = processingFeeCents,
        DiscountCents = 0,
        NetCents = sellerNetCents,
        Description = orderNumber > 0 ? $"Pedido #{orderNumber} ({method})" : $"Pagamento de pedido ({method})",
        OccurredAt = occurredAt,
    };

    public static LedgerEntry ForRefund(
        Guid sellerId,
        Guid refundId,
        Guid orderId,
        long amountCents,
        long sellerPartCents,
        long commissionPartCents,
        string? reason,
        DateTimeOffset occurredAt) => new(Ids.New())
    {
        SellerId = sellerId,
        OrderId = orderId,
        OrderNumber = null,
        Kind = LedgerEntryKind.OrderRefund,
        PaymentMethod = null,
        SourceKey = $"refund:{refundId:N}",
        YearMonth = FinancePeriod.FromTimestamp(occurredAt),
        GrossCents = -amountCents,
        CommissionCents = -commissionPartCents,
        ProcessingFeeCents = 0,
        DiscountCents = 0,
        NetCents = -sellerPartCents,
        Description = string.IsNullOrWhiteSpace(reason) ? "Estorno de pedido" : TrimTo($"Estorno: {reason.Trim()}", 300),
        OccurredAt = occurredAt,
    };

    public static LedgerEntry ForOnDeliveryDebit(
        Guid sellerId,
        Guid debitId,
        Guid orderId,
        int orderNumber,
        long orderTotalCents,
        long commissionCents,
        DateTimeOffset occurredAt) => new(Ids.New())
    {
        SellerId = sellerId,
        OrderId = orderId,
        OrderNumber = orderNumber > 0 ? orderNumber : null,
        Kind = LedgerEntryKind.OnDeliveryDebit,
        PaymentMethod = "on_delivery",
        SourceKey = $"cod_debit:{debitId:N}",
        YearMonth = FinancePeriod.FromTimestamp(occurredAt),
        GrossCents = orderTotalCents,
        CommissionCents = commissionCents,
        ProcessingFeeCents = 0,
        DiscountCents = 0,
        NetCents = -commissionCents,
        Description = orderNumber > 0 ? $"Comissão pedido #{orderNumber} (pago na entrega)" : "Comissão de pedido pago na entrega",
        OccurredAt = occurredAt,
    };

    public static LedgerEntry ForManualAdjustment(ManualAdjustment adjustment, DateTimeOffset occurredAt)
    {
        var isCredit = adjustment.Kind == AdjustmentKind.Credit;
        return new(Ids.New())
        {
            SellerId = adjustment.SellerId,
            OrderId = null,
            OrderNumber = null,
            Kind = isCredit ? LedgerEntryKind.ManualCredit : LedgerEntryKind.ManualDebit,
            PaymentMethod = null,
            SourceKey = $"adjustment:{adjustment.Id:N}",
            YearMonth = adjustment.YearMonth,
            GrossCents = 0,
            CommissionCents = adjustment.AppliesToCommission ? (isCredit ? -adjustment.AmountCents : adjustment.AmountCents) : 0,
            ProcessingFeeCents = 0,
            DiscountCents = 0,
            NetCents = isCredit ? adjustment.AmountCents : -adjustment.AmountCents,
            Description = TrimTo($"Ajuste manual ({(isCredit ? "crédito" : "débito")}): {adjustment.Reason}", 300),
            OccurredAt = occurredAt,
        };
    }

    private static string TrimTo(string value, int max) => value.Length <= max ? value : value[..max];
}

/// <summary>Controle de quitação de débitos de comissão de pagamento na entrega (RN-FIN-05).</summary>
public sealed class OnDeliveryDebitControl : AggregateRoot<Guid>, IOwnedBySeller
{
    private OnDeliveryDebitControl()
    {
    }

    private OnDeliveryDebitControl(Guid id)
        : base(id)
    {
    }

    public Guid SellerId { get; private set; }

    public Guid OrderId { get; private set; }

    public int OrderNumber { get; private set; }

    public Guid SourceDebitId { get; private set; }

    public long OrderTotalCents { get; private set; }

    public long AmountCents { get; private set; }

    public DebitStatus Status { get; private set; }

    public string? SettlementReference { get; private set; }

    public Guid? SettledBy { get; private set; }

    public DateTimeOffset? SettledAt { get; private set; }

    public DateTimeOffset RecordedAt { get; private set; }

    public static OnDeliveryDebitControl Open(Guid sellerId, Guid sourceDebitId, Guid orderId, int orderNumber, long orderTotalCents, long amountCents, DateTimeOffset recordedAt) => new(Ids.New())
    {
        SellerId = sellerId,
        SourceDebitId = sourceDebitId,
        OrderId = orderId,
        OrderNumber = orderNumber,
        OrderTotalCents = orderTotalCents,
        AmountCents = amountCents,
        Status = DebitStatus.Open,
        RecordedAt = recordedAt,
    };

    public Result Settle(Guid settledBy, string reference, DateTimeOffset now)
    {
        if (Status == DebitStatus.Settled)
        {
            return FinanceErrors.AlreadySettled;
        }

        var clean = reference?.Trim() ?? string.Empty;
        if (clean.Length == 0)
        {
            return FinanceErrors.ReferenceRequired;
        }

        Status = DebitStatus.Settled;
        SettlementReference = clean.Length > 120 ? clean[..120] : clean;
        SettledBy = settledBy;
        SettledAt = now;
        return Result.Success();
    }
}

/// <summary>Ajuste manual auditado com aprovação em dupla alçada acima do limite (RN-FIN-01, CA-FIN-05).</summary>
public sealed class ManualAdjustment : AggregateRoot<Guid>, IOwnedBySeller
{
    public const int MinReasonLength = 5;
    public const int MaxReasonLength = 300;

    private ManualAdjustment()
    {
    }

    private ManualAdjustment(Guid id)
        : base(id)
    {
    }

    public Guid SellerId { get; private set; }

    public AdjustmentKind Kind { get; private set; }

    public bool AppliesToCommission { get; private set; }

    public long AmountCents { get; private set; }

    public string Reason { get; private set; } = string.Empty;

    public string YearMonth { get; private set; } = string.Empty;

    public AdjustmentStatus Status { get; private set; }

    public bool RequiresSecondApproval { get; private set; }

    public Guid RequestedBy { get; private set; }

    public DateTimeOffset RequestedAt { get; private set; }

    public Guid? ReviewedBy { get; private set; }

    public DateTimeOffset? ReviewedAt { get; private set; }

    public string? ReviewNote { get; private set; }

    public Guid? LedgerEntryId { get; private set; }

    public static Result<ManualAdjustment> Request(
        Guid sellerId,
        AdjustmentKind kind,
        bool appliesToCommission,
        long amountCents,
        string? reason,
        string yearMonth,
        Guid requestedBy,
        long dualApprovalThresholdCents,
        DateTimeOffset now)
    {
        if (amountCents <= 0)
        {
            return FinanceErrors.InvalidAmount;
        }

        var cleanReason = reason?.Trim() ?? string.Empty;
        if (cleanReason.Length < MinReasonLength)
        {
            return FinanceErrors.ReasonRequired;
        }

        if (cleanReason.Length > MaxReasonLength)
        {
            return FinanceErrors.ReasonTooLong;
        }

        var needsSecond = amountCents > dualApprovalThresholdCents;
        return new ManualAdjustment(Ids.New())
        {
            SellerId = sellerId,
            Kind = kind,
            AppliesToCommission = appliesToCommission,
            AmountCents = amountCents,
            Reason = cleanReason,
            YearMonth = yearMonth,
            Status = needsSecond ? AdjustmentStatus.PendingApproval : AdjustmentStatus.Approved,
            RequiresSecondApproval = needsSecond,
            RequestedBy = requestedBy,
            RequestedAt = now,
            ReviewedBy = needsSecond ? null : requestedBy,
            ReviewedAt = needsSecond ? null : now,
        };
    }

    public Result Review(Guid reviewedBy, bool approve, string? note, DateTimeOffset now)
    {
        if (Status != AdjustmentStatus.PendingApproval)
        {
            return FinanceErrors.AlreadyReviewed;
        }

        if (RequiresSecondApproval && reviewedBy == RequestedBy)
        {
            return FinanceErrors.SelfApprovalForbidden;
        }

        Status = approve ? AdjustmentStatus.Approved : AdjustmentStatus.Rejected;
        ReviewedBy = reviewedBy;
        ReviewedAt = now;
        var clean = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        ReviewNote = clean is { Length: > 300 } ? clean[..300] : clean;
        return Result.Success();
    }

    public void LinkLedgerEntry(Guid ledgerEntryId) => LedgerEntryId = ledgerEntryId;
}

/// <summary>NFS-e mensal da comissão prestada pelo MAWI à loja (SPEC-FIN-001 RN-FIN-06, docs/03 §4).</summary>
public sealed class CommissionInvoice : AggregateRoot<Guid>, IOwnedBySeller
{
    private CommissionInvoice()
    {
    }

    private CommissionInvoice(Guid id)
        : base(id)
    {
    }

    public Guid SellerId { get; private set; }

    public string YearMonth { get; private set; } = string.Empty;

    public long CommissionBaseCents { get; private set; }

    public InvoiceStatus Status { get; private set; }

    public string Provider { get; private set; } = string.Empty;

    public string InvoiceNumber { get; private set; } = string.Empty;

    public string VerificationCode { get; private set; } = string.Empty;

    public string? PdfUrl { get; private set; }

    public Guid IssuedBy { get; private set; }

    public DateTimeOffset IssuedAt { get; private set; }

    public static CommissionInvoice Issue(
        Guid sellerId,
        string yearMonth,
        long commissionBaseCents,
        string provider,
        string invoiceNumber,
        string verificationCode,
        string? pdfUrl,
        Guid issuedBy,
        DateTimeOffset now) => new(Ids.New())
    {
        SellerId = sellerId,
        YearMonth = yearMonth,
        CommissionBaseCents = commissionBaseCents,
        Status = InvoiceStatus.Issued,
        Provider = provider,
        InvoiceNumber = invoiceNumber,
        VerificationCode = verificationCode,
        PdfUrl = pdfUrl,
        IssuedBy = issuedBy,
        IssuedAt = now,
    };
}

public sealed record StatementSummary(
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
    long CommissionNetForInvoiceCents)
{
    public static StatementSummary Compute(IEnumerable<LedgerEntry> entries, long openDebitCents)
    {
        var list = entries as IReadOnlyList<LedgerEntry> ?? entries.ToList();
        var gross = list.Where(e => e.Kind is LedgerEntryKind.OrderPayment or LedgerEntryKind.OnDeliveryDebit).Sum(e => e.GrossCents);
        var refundedGross = -list.Where(e => e.Kind == LedgerEntryKind.OrderRefund).Sum(e => e.GrossCents);
        var commission = list.Sum(e => e.CommissionCents);
        var processingFee = list.Sum(e => e.ProcessingFeeCents);
        var discount = list.Sum(e => e.DiscountCents);
        var adjustmentsNet = list.Where(e => e.Kind is LedgerEntryKind.ManualCredit or LedgerEntryKind.ManualDebit).Sum(e => e.NetCents);
        var onlineNet = list.Where(e => e.Kind is LedgerEntryKind.OrderPayment or LedgerEntryKind.OrderRefund).Sum(e => e.NetCents);
        var onDeliveryCommission = list.Where(e => e.Kind == LedgerEntryKind.OnDeliveryDebit).Sum(e => e.CommissionCents);
        var net = list.Sum(e => e.NetCents);
        return new StatementSummary(
            gross,
            refundedGross,
            commission,
            processingFee,
            discount,
            adjustmentsNet,
            onlineNet,
            onDeliveryCommission,
            net,
            openDebitCents,
            commission);
    }
}

/// <summary>Exportação CSV mensal compatível com Excel pt-BR e protegida contra CSV injection (RN-FIN-08, CA-FIN-06).</summary>
public static class FinanceCsvExporter
{
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    public static byte[] Build(string yearMonth, IReadOnlyList<LedgerEntry> entries, StatementSummary summary)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Data;Tipo;Pedido;Metodo;Descricao;Bruto (R$);Comissao (R$);Taxa (R$);Desconto (R$);Liquido (R$);Liquido (centavos)");
        foreach (var e in entries.OrderBy(x => x.OccurredAt))
        {
            var dt = e.OccurredAt.ToOffset(FinancePeriod.BrasiliaOffset).ToString("dd/MM/yyyy HH:mm", PtBr);
            var order = e.OrderNumber is { } num ? $"#{num}" : (e.OrderId?.ToString() ?? string.Empty);
            sb.Append(Cell(dt)).Append(';')
                .Append(Cell(KindLabel(e.Kind))).Append(';')
                .Append(Cell(order)).Append(';')
                .Append(Cell(e.PaymentMethod ?? string.Empty)).Append(';')
                .Append(Cell(e.Description)).Append(';')
                .Append(Money(e.GrossCents)).Append(';')
                .Append(Money(e.CommissionCents)).Append(';')
                .Append(Money(e.ProcessingFeeCents)).Append(';')
                .Append(Money(e.DiscountCents)).Append(';')
                .Append(Money(e.NetCents)).Append(';')
                .Append(e.NetCents.ToString(CultureInfo.InvariantCulture))
                .AppendLine();
        }

        sb.Append(Cell($"TOTAL {yearMonth}")).Append(";;;;;")
            .Append(Money(summary.GrossCents - summary.RefundedGrossCents)).Append(';')
            .Append(Money(summary.CommissionCents)).Append(';')
            .Append(Money(summary.ProcessingFeeCents)).Append(';')
            .Append(Money(summary.DiscountCents)).Append(';')
            .Append(Money(summary.NetCents)).Append(';')
            .Append(summary.NetCents.ToString(CultureInfo.InvariantCulture))
            .AppendLine();

        var bom = Encoding.UTF8.GetPreamble();
        var body = Encoding.UTF8.GetBytes(sb.ToString());
        var result = new byte[bom.Length + body.Length];
        Buffer.BlockCopy(bom, 0, result, 0, bom.Length);
        Buffer.BlockCopy(body, 0, result, bom.Length, body.Length);
        return result;
    }

    public static string SanitizeCell(string? value)
    {
        var text = (value ?? string.Empty).Replace("\r\n", " ").Replace('\n', ' ').Replace('\r', ' ');
        if (text.Length > 0 && text[0] is '=' or '+' or '-' or '@' or '\t')
        {
            text = "'" + text;
        }

        return text;
    }

    private static string Cell(string? raw)
    {
        var safe = SanitizeCell(raw);
        return safe.IndexOfAny([';', '"']) >= 0 ? $"\"{safe.Replace("\"", "\"\"")}\"" : safe;
    }

    private static string Money(long cents) => (cents / 100m).ToString("0.00", PtBr);

    private static string KindLabel(LedgerEntryKind kind) => kind switch
    {
        LedgerEntryKind.OrderPayment => "Pagamento online",
        LedgerEntryKind.OrderRefund => "Estorno",
        LedgerEntryKind.OnDeliveryDebit => "Debito na entrega",
        LedgerEntryKind.ManualCredit => "Ajuste credito",
        _ => "Ajuste debito",
    };
}
