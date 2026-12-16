using Mawi.Market.SharedKernel.Events;

namespace Mawi.Market.Modules.Finance.Contracts;

public static class FinanceModuleInfo
{
    public const string Code = "finance";
    public const string Schema = "finance";
}

public static class FinancePermissions
{
    /// <summary>Consulta extratos, débitos, ajustes e conciliação no Backoffice.</summary>
    public const string Read = "finance.read";

    /// <summary>Solicita ajuste manual (RN-FIN-01) e dá baixa em débitos na entrega.</summary>
    public const string Adjust = "finance.adjust";

    /// <summary>Aprova/rejeita ajustes acima do limite (2º operador) e emite NFS-e da comissão.</summary>
    public const string Approve = "finance.approve";
}

public sealed record CommissionInvoiceIssuedIntegrationEvent(
    Guid InvoiceId,
    Guid StoreId,
    string YearMonth,
    long CommissionBaseCents,
    string InvoiceNumber) : IntegrationEvent(StoreId);

/// <summary>Repasse liquidado para a loja (docs/12 §2, SPEC-PRT-001).</summary>
public sealed record PayoutPaidIntegrationEvent(
    Guid PayoutId,
    Guid StoreId,
    long AmountCents,
    DateTimeOffset PaidAt) : IntegrationEvent(StoreId);

public sealed record PartnerLedgerEntrySnapshot(
    Guid Id,
    Guid? OrderId,
    int? OrderNumber,
    string Kind,
    string? PaymentMethod,
    long GrossCents,
    long CommissionCents,
    long ProcessingFeeCents,
    long DiscountCents,
    long NetCents,
    string Description,
    DateTimeOffset OccurredAt);

public sealed record PartnerFinanceStatementSnapshot(
    string YearMonth,
    long GrossCents,
    long RefundedGrossCents,
    long CommissionCents,
    long NetCents,
    long OpenDebitCents,
    IReadOnlyList<PartnerLedgerEntrySnapshot> Entries);

/// <summary>Consulta de extrato financeiro da loja via API de Parceiros (escopo <c>finance:read</c>).</summary>
public interface IFinancePartnerGateway
{
    Task<Mawi.Market.SharedKernel.Results.Result<PartnerFinanceStatementSnapshot>> GetStatementAsync(
        Guid sellerId,
        string? yearMonth,
        CancellationToken cancellationToken);
}
