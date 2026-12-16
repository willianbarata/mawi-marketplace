using Mawi.Market.SharedKernel.Events;

namespace Mawi.Market.Modules.Listings.Contracts;

public static class ListingsModuleInfo
{
    public const string Code = "listings";
    public const string Schema = "listings";
}

public static class ListingsPermissions
{
    public const string Manage = "listings.manage";
}

public enum ListingModerationOutcome
{
    Approved = 0,
    PendingReview = 1,
    Rejected = 2,
    Blocked = 3,
}

public sealed record ListingModerationDecision(
    ListingModerationOutcome Outcome,
    string? Reason = null,
    string? ErrorCode = null);

public sealed record ListingModerationInput(
    Guid ListingId,
    Guid OwnerAccountId,
    Guid CategoryId,
    string Title,
    string Description,
    long? PriceCents,
    IReadOnlyList<string> PhotoHashes,
    string? City = null,
    int ActiveListingsCount = 0);

/// <summary>Snapshot do anúncio para decisões de moderação, denúncias e recursos no módulo <c>trust</c> (SPEC-TNS-001).</summary>
public sealed record ListingModerationSnapshot(
    Guid ListingId,
    Guid OwnerAccountId,
    Guid CategoryId,
    string Title,
    string Slug,
    long? PriceCents,
    string City,
    string Status,
    string? RejectionReason);

public enum ListingModerationAction
{
    Approve = 0,
    Reject = 1,
    UnpublishForReview = 2,
    Remove = 3,
}

/// <summary>Callback de moderação exposto por <c>listings</c> e consumido pelo módulo <c>trust</c> (SPEC-TNS-001).</summary>
public interface IListingModerationCallback
{
    Task<ListingModerationSnapshot?> GetListingAsync(Guid listingId, CancellationToken cancellationToken);

    Task<IReadOnlyList<long>> GetPublishedPricesInCategoryAsync(Guid categoryId, Guid? excludeListingId, CancellationToken cancellationToken);

    Task<int> CountOwnerSalesSinceAsync(Guid ownerAccountId, DateTimeOffset since, CancellationToken cancellationToken);

    Task<bool> ApplyActionAsync(Guid listingId, ListingModerationAction action, string? reason, CancellationToken cancellationToken);
}

/// <summary>
/// Porta de moderação automática/humana (SPEC-CLS-001 §6.2).
/// Implementação padrão aprova após regras locais; o módulo <c>trust</c> (Etapa 19) substitui esta porta com fila humana e regras de fraude.
/// </summary>
public interface IListingModerationGate
{
    Task<ListingModerationDecision> EvaluateAsync(ListingModerationInput input, CancellationToken cancellationToken);
}

/// <summary>Snapshot somente-leitura para indexação do Desapega no módulo <c>search</c> (Etapa 21).</summary>
public sealed record ListingSearchSnapshot(
    Guid ListingId,
    Guid OwnerAccountId,
    Guid CategoryId,
    string Title,
    string Slug,
    string Description,
    long? PriceCents,
    string Condition,
    string City,
    string State,
    string District,
    double? ApproxLatitude,
    double? ApproxLongitude,
    string? CoverThumbUrl,
    IReadOnlyDictionary<string, string> Attributes,
    DateTimeOffset PublishedAt);

public interface IListingsSearchSource
{
    Task<ListingSearchSnapshot?> GetPublishedListingAsync(Guid listingId, CancellationToken cancellationToken);

    Task<IReadOnlyList<ListingSearchSnapshot>> ListPublishedListingsAsync(CancellationToken cancellationToken);
}

public sealed record ListingPublishedIntegrationEvent(
    Guid ListingId,
    Guid OwnerAccountId,
    Guid CategoryId,
    string Title,
    string City,
    string State) : IntegrationEvent;

public sealed record ListingUpdatedIntegrationEvent(Guid ListingId, Guid OwnerAccountId) : IntegrationEvent;

public sealed record ListingRemovedIntegrationEvent(Guid ListingId, Guid OwnerAccountId, string Reason) : IntegrationEvent;

/// <summary>Preço reduzido em anúncio publicado: notifica quem favoritou (RN-CLS-05, Etapa 21).</summary>
public sealed record ListingPriceDroppedIntegrationEvent(
    Guid ListingId,
    Guid OwnerAccountId,
    string Title,
    long PreviousPriceCents,
    long NewPriceCents) : IntegrationEvent;

/// <summary>Anúncio vence em 3 dias: avisa o anunciante para renovar (RN-CLS-02).</summary>
public sealed record ListingExpiringSoonIntegrationEvent(
    Guid ListingId,
    Guid OwnerAccountId,
    string Title,
    DateTimeOffset ExpiresAt) : IntegrationEvent;
