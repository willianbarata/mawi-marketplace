using Mawi.Market.SharedKernel.Events;

namespace Mawi.Market.Modules.Support.Contracts;

public static class SupportModuleInfo
{
    public const string Code = "support";
    public const string Schema = "support";
}

public static class SupportPermissions
{
    /// <summary>Consulta fila e detalhes de chamados no Backoffice.</summary>
    public const string Read = "support.read";

    /// <summary>Responde, grava notas internas, resolve e aciona reembolsos (junto com payments.refund).</summary>
    public const string Manage = "support.manage";
}

public sealed record SupportTicketOpenedIntegrationEvent(
    Guid TicketId,
    Guid OrderId,
    Guid StoreId,
    Guid CustomerId,
    string Reason) : IntegrationEvent(StoreId);

/// <summary>RN-SUP-01: disputa aberta congela o valor em disputa até a decisão.</summary>
public sealed record SupportDisputeOpenedIntegrationEvent(
    Guid TicketId,
    Guid OrderId,
    Guid StoreId,
    long DisputedCents) : IntegrationEvent(StoreId);

public sealed record SupportDisputeResolvedIntegrationEvent(
    Guid TicketId,
    Guid OrderId,
    Guid StoreId,
    string Resolution,
    long RefundedCents) : IntegrationEvent(StoreId);
