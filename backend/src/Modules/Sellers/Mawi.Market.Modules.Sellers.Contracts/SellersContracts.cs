using Mawi.Market.SharedKernel.Events;

namespace Mawi.Market.Modules.Sellers.Contracts;

public static class SellersModuleInfo
{
    public const string Code = "sellers";
    public const string Schema = "sellers";

    /// <summary>Fuso das cidades do piloto (horário da loja, SPEC-SEL-002). Vira dado da cidade quando houver outro fuso.</summary>
    public const string PilotTimeZone = "America/Sao_Paulo";
}

/// <summary>Papéis da equipe como texto (iguais aos da API).</summary>
public static class SellerRoleNames
{
    public const string Owner = "owner";
    public const string Manager = "manager";
    public const string Attendant = "attendant";
    public const string Kitchen = "kitchen";
    public const string Finance = "finance";

    /// <summary>Entregador da própria loja (SPEC-DLV-001, RN-DLV1-01).</summary>
    public const string Courier = "courier";
}

public static class SellersPermissions
{
    /// <summary>Operador MAWI que revisa lojas e licenças (backoffice).</summary>
    public const string Review = "sellers.review";
}

/// <summary>Tipos de licença (SPEC-SEL-001 §6.1). Categoria regulada exige a licença válida (RN-SEL-01).</summary>
public static class LicenseTypes
{
    public const string AnpGlpReseller = "anp_glp_reseller";
    public const string OperatingPermit = "operating_permit";
    public const string SanitaryLicense = "sanitary_license";
    public const string Afe = "afe";
    public const string Crf = "crf";

    public static readonly IReadOnlyCollection<string> All = [AnpGlpReseller, OperatingPermit, SanitaryLicense, Afe, Crf];
}

/// <summary>Consultas que outros módulos fazem sobre lojas (implementada pelo módulo sellers).</summary>
public interface ISellerDirectory
{
    /// <summary>Lojas de que a conta é membro (vão para o token do Portal do Parceiro, RN-SEL-06).</summary>
    Task<IReadOnlyList<Guid>> SellerIdsForAccountAsync(Guid accountId, CancellationToken cancellationToken);

    /// <summary>Licença do tipo aprovada e dentro da validade (catálogo usa para liberar categoria regulada, CA-SEL-01/07).</summary>
    Task<bool> HasValidLicenseAsync(Guid sellerId, string licenseType, CancellationToken cancellationToken);

    /// <summary>Loja aprovada (só ela aparece para consumidores, RN-SEL-04, CA-SEL-04).</summary>
    Task<bool> IsApprovedAsync(Guid sellerId, CancellationToken cancellationToken);

    /// <summary>A conta é dona da loja (lido do banco, vale na hora).</summary>
    Task<bool> IsOwnerAsync(Guid sellerId, Guid accountId, CancellationToken cancellationToken);

    /// <summary>A conta é dona ou gerente da loja (pode editar dados e áreas de entrega).</summary>
    Task<bool> CanEditStoreAsync(Guid sellerId, Guid accountId, CancellationToken cancellationToken);

    /// <summary>Cidade e UF do endereço da loja, se preenchido.</summary>
    Task<(string City, string State)?> GetCityAsync(Guid sellerId, CancellationToken cancellationToken);

    /// <summary>Loja visível ao consumidor pelo slug (aprovada e em cidade aberta, CA-SEL-04 e RN-SEL-08); nulo se não.</summary>
    Task<VisibleSellerRef?> FindVisibleBySlugAsync(string slug, CancellationToken cancellationToken);

    /// <summary>A conta é membro (qualquer papel) da loja.</summary>
    Task<bool> IsMemberAsync(Guid sellerId, Guid accountId, CancellationToken cancellationToken);

    /// <summary>Papel da conta na loja (<see cref="SellerRoleNames"/>), lido na hora; nulo se não é membro.</summary>
    Task<string?> GetRoleAsync(Guid sellerId, Guid accountId, CancellationToken cancellationToken);

    /// <summary>Loja visível pelo id (mesma regra de <see cref="FindVisibleBySlugAsync"/>).</summary>
    Task<VisibleSellerRef?> FindVisibleAsync(Guid sellerId, CancellationToken cancellationToken);

    /// <summary>Contas da equipe com o papel (ex.: entregadores da loja).</summary>
    Task<IReadOnlyList<Guid>> MembersWithRoleAsync(Guid sellerId, string role, CancellationToken cancellationToken);
}

public sealed record VisibleSellerRef(
    Guid Id,
    string Slug,
    string TradeName,
    string City,
    string State,
    string? PublicPhone = null,
    string? LogoUrl = null,
    string? LogoThumbUrl = null,
    string? CoverUrl = null,
    string? CoverThumbUrl = null,
    string? AddressLine = null);

/// <summary>Estado efetivo da loja (SPEC-SEL-002): open, closed, paused ou closed_manually; <c>Until</c> = fim da pausa ou próxima abertura.</summary>
public sealed record StoreStatusRef(string State, DateTimeOffset? Until)
{
    public bool IsOpen => State == StoreStates.Open;
}

/// <summary>Loja aprovada, suspensa ou com perfil/marca alterado (SPEC-SRC-001).</summary>
public sealed record SellerSearchChangedIntegrationEvent(Guid StoreId) : IntegrationEvent(StoreId);

/// <summary>Snapshot somente-leitura de loja visível para indexação no módulo search.</summary>
public sealed record SellerSearchSnapshot(
    Guid SellerId,
    string Slug,
    string TradeName,
    string? District,
    string City,
    string State,
    string? LogoThumbUrl,
    DateTimeOffset UpdatedAt);

public interface ISellerSearchSource
{
    Task<SellerSearchSnapshot?> GetVisibleSellerAsync(Guid sellerId, CancellationToken cancellationToken);

    Task<IReadOnlyList<SellerSearchSnapshot>> ListVisibleSellersAsync(CancellationToken cancellationToken);
}

public static class StoreStates
{
    public const string Open = "open";
    public const string Closed = "closed";
    public const string Paused = "paused";
    public const string ClosedManually = "closed_manually";
}

/// <summary>Abrir/fechar/pausar visto de fora do módulo (catálogo e pedidos).</summary>
public interface IStoreAvailability
{
    /// <summary>Estado agora. Loja que não está visível ao consumidor nunca está aberta (RN-SEL2-03).</summary>
    Task<StoreStatusRef> GetStatusAsync(Guid sellerId, CancellationToken cancellationToken);

    /// <summary>Pausa automática, sem membro (RN-DLV-01 / RN-ORD-06). Registrada na auditoria.</summary>
    Task PauseAutomaticallyAsync(Guid sellerId, int minutes, string reason, CancellationToken cancellationToken);
}

public sealed record SellerSubmittedIntegrationEvent(Guid StoreId, string TradeName) : IntegrationEvent(StoreId);

public sealed record SellerApprovedIntegrationEvent(Guid StoreId) : IntegrationEvent(StoreId);

public sealed record SellerSuspendedIntegrationEvent(Guid StoreId, string Reason) : IntegrationEvent(StoreId);

/// <summary>Licença vence em até 30 dias: avisar dono e gerentes (CA-SEL-08).</summary>
public sealed record LicenseExpiringIntegrationEvent(Guid StoreId, string LicenseType, DateOnly ValidUntil, IReadOnlyList<Guid> NotifyAccountIds) : IntegrationEvent(StoreId);

/// <summary>Licença venceu: catálogo suspende os itens da categoria e a loja é avisada (CA-SEL-02).</summary>
public sealed record LicenseExpiredIntegrationEvent(Guid StoreId, string LicenseType, IReadOnlyList<Guid> NotifyAccountIds) : IntegrationEvent(StoreId);

/// <summary>Convite para a equipe de uma loja (o envio por WhatsApp fica com notificações).</summary>
public sealed record MemberInvitedIntegrationEvent(Guid StoreId, Guid InvitationId, string Phone, string Role) : IntegrationEvent(StoreId);

/// <summary>Loja pausada automaticamente pelo MAWI ou manualmente (docs/12 §2, SPEC-PRT-001).</summary>
public sealed record StorePausedIntegrationEvent(Guid StoreId, string Reason, DateTimeOffset? Until, bool Automatic) : IntegrationEvent(StoreId);

/// <summary>Controle de abrir/fechar/pausar loja via API de Parceiros (escopo <c>store:write</c>).</summary>
public interface ISellerPartnerGateway
{
    Task<Mawi.Market.SharedKernel.Results.Result<StoreStatusRef>> SetStatusAsync(
        Guid sellerId,
        string action,
        int? pauseMinutes,
        string? reason,
        CancellationToken cancellationToken);
}
