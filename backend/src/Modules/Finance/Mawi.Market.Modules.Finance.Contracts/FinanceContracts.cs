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
