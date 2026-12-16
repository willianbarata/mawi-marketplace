using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Mawi.Market.SharedKernel.Domain;
using Mawi.Market.SharedKernel.Results;

namespace Mawi.Market.Modules.Listings.Domain;

public static class ListingsErrors
{
    public static readonly Error NotFound = Error.NotFound("listings.not_found", "Anúncio não encontrado.");
    public static readonly Error TitleInvalid = Error.Validation("listings.title_invalid", "Informe um título entre 4 e 100 caracteres.");
    public static readonly Error DescriptionInvalid = Error.Validation("listings.description_invalid", "Informe uma descrição entre 10 e 2.000 caracteres.");
    public static readonly Error PriceInvalid = Error.Validation("listings.price_invalid", "O preço deve ser zero ou positivo (até R$ 50.000.000).");
    public static readonly Error ConditionInvalid = Error.Validation("listings.condition_invalid", "Estado do item inválido.");
    public static readonly Error LocationInvalid = Error.Validation("listings.location_invalid", "Informe bairro, cidade e UF válidos.");
    public static readonly Error CityNotServed = Error.Validation("listings.city_not_served", "Ainda não atendemos esta cidade no Desapega.");
    public static readonly Error CategoryInvalid = Error.Validation("listings.category_invalid", "Escolha uma categoria ativa do Desapega.");
    public static readonly Error CategoryProhibited = Error.Failure("listings.category_prohibited", "Esta categoria é proibida pelas regras do MAWI (RN-CLS-07).");
    public static readonly Error AttributesMissing = Error.Validation("listings.attributes_missing", "Preencha todos os atributos obrigatórios da categoria.");
    public static readonly Error PhotosLimit = Error.Failure("listings.photos_limit", "Cada anúncio aceita no máximo 10 fotos (RN-CLS-01).");
    public static readonly Error PhotoInvalid = Error.Validation("listings.photo_invalid", "Envie uma imagem JPEG, PNG ou WebP válida de até 5 MB.");
    public static readonly Error PhotoNotFound = Error.NotFound("listings.photo_not_found", "Foto não encontrada neste anúncio.");
    public static readonly Error PhotoRequiredToPublish = Error.Validation("listings.photo_required", "Envie pelo menos 1 foto antes de publicar o anúncio.");
    public static readonly Error InvalidTransition = Error.Conflict("listings.invalid_transition", "Esta ação não vale para a situação atual do anúncio.");
    public static readonly Error ActiveLimitReached = Error.Conflict("listings.active_limit_reached", "Você atingiu o limite de anúncios ativos para esta categoria ou conta (RN-CLS-03).");
    public static readonly Error DuplicateDetected = Error.Conflict("listings.duplicate_detected", "Encontramos um anúncio seu muito parecido ou com a mesma foto (RN-CLS-04).");
    public static readonly Error FreeRenewalExhausted = Error.Conflict("listings.free_renewal_exhausted", "Você já usou a renovação gratuita deste anúncio (RN-CLS-02).");
    public static readonly Error RenewTooEarly = Error.Conflict("listings.renew_too_early", "A renovação gratuita abre nos últimos 7 dias antes do vencimento ou após expirar.");
    public static readonly Error AlertInvalid = Error.Validation("listings.alert_invalid", "Informe um nome e pelo menos um critério (termo, categoria ou cidade) para o alerta.");
    public static readonly Error AlertsLimitReached = Error.Conflict("listings.alerts_limit_reached", "Você atingiu o limite máximo de 10 alertas de busca salvos.");
    public static readonly Error AlertNotFound = Error.NotFound("listings.alert_not_found", "Alerta de busca não encontrado.");
}

public enum ListingStatus
{
    Draft = 0,
    UnderReview = 1,
    Published = 2,
    Paused = 3,
    Sold = 4,
    Expired = 5,
    Rejected = 6,
    Removed = 7,
}

public enum ListingCondition
{
    New = 0,
    LikeNew = 1,
    Used = 2,
    ForParts = 3,
    NotApplicable = 4,
}

public sealed record ListingPhoto(Guid Id, string Key, string ThumbKey, string ContentHash, int Position);

public sealed record ListingDraft(
    Guid CategoryId,
    Guid RootCategoryId,
    string Title,
    string Description,
    long? PriceCents,
    ListingCondition Condition,
    bool AcceptsTrade,
    IReadOnlyDictionary<string, string>? Attributes,
    string City,
    string State,
    string District,
    double? Latitude,
    double? Longitude);

/// <summary>RN-CLS-06 / RN-GEO-02: nunca guarda coordenada exata de anunciante PF (~1,1 km).</summary>
public static class ApproximateCoords
{
    public static (double? Latitude, double? Longitude) Round(double? lat, double? lng)
    {
        if (lat is null || lng is null)
        {
            return (null, null);
        }

        if (lat is < -90 or > 90 || lng is < -180 or > 180)
        {
            return (null, null);
        }

        return (Math.Round(lat.Value, 2, MidpointRounding.AwayFromZero), Math.Round(lng.Value, 2, MidpointRounding.AwayFromZero));
    }
}

/// <summary>RN-CLS-04: normalização e similaridade Jaccard de tokens para detectar anúncios duplicados.</summary>
public static partial class ListingTextSimilarity
{
    public static string Normalize(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        var decomposed = text.Trim().ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);
        foreach (var ch in decomposed)
        {
            var cat = CharUnicodeInfo.GetUnicodeCategory(ch);
            if (cat == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            sb.Append(char.IsLetterOrDigit(ch) ? ch : ' ');
        }

        return MultiSpaceRegex().Replace(sb.ToString(), " ").Trim();
    }

    public static double Jaccard(string a, string b)
    {
        var na = Normalize(a);
        var nb = Normalize(b);
        if (na.Length == 0 || nb.Length == 0)
        {
            return 0;
        }

        if (string.Equals(na, nb, StringComparison.Ordinal))
        {
            return 1.0;
        }

        var ta = na.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.Ordinal);
        var tb = nb.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.Ordinal);
        var union = ta.Union(tb).Count();
        return union == 0 ? 0 : (double)ta.Intersect(tb).Count() / union;
    }

    public static string BuildSlug(string title, Guid id)
    {
        var normalized = Normalize(title).Replace(' ', '-');
        if (normalized.Length > 60)
        {
            normalized = normalized[..60].TrimEnd('-');
        }

        if (string.IsNullOrEmpty(normalized))
        {
            normalized = "anuncio";
        }

        var suffix = id.ToString("N")[^6..];
        return $"{normalized}-{suffix}";
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex MultiSpaceRegex();
}

/// <summary>Agregado do anúncio no Desapega (SPEC-CLS-001, docs/30 §2).</summary>
public sealed class Listing : AggregateRoot<Guid>
{
    public const int MaxPhotos = 10;
    public const long MaxPriceCents = 5_000_000_000;
    public const int DefaultValidityDays = 60;

    private Listing()
    {
    }

    private Listing(Guid id)
        : base(id)
    {
    }

    public Guid OwnerAccountId { get; private set; }

    public Guid CategoryId { get; private set; }

    public Guid RootCategoryId { get; private set; }

    public string Title { get; private set; } = string.Empty;

    public string NormalizedTitle { get; private set; } = string.Empty;

    public string Slug { get; private set; } = string.Empty;

    public string Description { get; private set; } = string.Empty;

    public long? PriceCents { get; private set; }

    public long? PreviousPriceCents { get; private set; }

    public ListingCondition Condition { get; private set; }

    public bool AcceptsTrade { get; private set; }

    public Dictionary<string, string> Attributes { get; private set; } = [];

    public string City { get; private set; } = string.Empty;

    public string State { get; private set; } = string.Empty;

    public string District { get; private set; } = string.Empty;

    public double? ApproxLatitude { get; private set; }

    public double? ApproxLongitude { get; private set; }

    public ListingStatus Status { get; private set; }

    public string? RejectionReason { get; private set; }

    public List<ListingPhoto> Photos { get; private set; } = [];

    public DateTimeOffset? PublishedAt { get; private set; }

    public DateTimeOffset? ExpiresAt { get; private set; }

    public DateTimeOffset? ExpiringNotifiedAt { get; private set; }

    public int RenewCount { get; private set; }

    public Guid? SoldToAccountId { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public bool CountsTowardActiveLimit =>
        Status is ListingStatus.Published or ListingStatus.UnderReview or ListingStatus.Paused;

    public static Result<Listing> CreateDraft(Guid ownerAccountId, ListingDraft draft, DateTimeOffset now)
    {
        var check = Validate(draft);
        if (check.IsFailure)
        {
            return check.Error;
        }

        var id = Ids.New();
        var (lat, lng) = ApproximateCoords.Round(draft.Latitude, draft.Longitude);
        var title = draft.Title.Trim();
        return new Listing(id)
        {
            OwnerAccountId = ownerAccountId,
            CategoryId = draft.CategoryId,
            RootCategoryId = draft.RootCategoryId,
            Title = title,
            NormalizedTitle = ListingTextSimilarity.Normalize(title),
            Slug = ListingTextSimilarity.BuildSlug(title, id),
            Description = draft.Description.Trim(),
            PriceCents = draft.PriceCents,
            Condition = draft.Condition,
            AcceptsTrade = draft.AcceptsTrade,
            Attributes = NormalizeAttributes(draft.Attributes),
            City = draft.City.Trim(),
            State = draft.State.Trim().ToUpperInvariant(),
            District = draft.District.Trim(),
            ApproxLatitude = lat,
            ApproxLongitude = lng,
            Status = ListingStatus.Draft,
            CreatedAt = now,
            UpdatedAt = now,
        };
    }

    public Result<(bool TitleChanged, bool PriceDropped, long? OldPriceCents)> Update(ListingDraft draft, DateTimeOffset now)
    {
        if (Status is ListingStatus.Sold or ListingStatus.Removed)
        {
            return ListingsErrors.InvalidTransition;
        }

        var check = Validate(draft);
        if (check.IsFailure)
        {
            return check.Error;
        }

        var newTitle = draft.Title.Trim();
        var titleChanged = !string.Equals(Title, newTitle, StringComparison.Ordinal);
        var oldPrice = PriceCents;
        var priceDropped = Status == ListingStatus.Published
            && oldPrice.HasValue
            && draft.PriceCents.HasValue
            && draft.PriceCents.Value < oldPrice.Value;

        if (priceDropped)
        {
            PreviousPriceCents = oldPrice;
        }

        CategoryId = draft.CategoryId;
        RootCategoryId = draft.RootCategoryId;
        Title = newTitle;
        NormalizedTitle = ListingTextSimilarity.Normalize(newTitle);
        Description = draft.Description.Trim();
        PriceCents = draft.PriceCents;
        Condition = draft.Condition;
        AcceptsTrade = draft.AcceptsTrade;
        Attributes = NormalizeAttributes(draft.Attributes);
        City = draft.City.Trim();
        State = draft.State.Trim().ToUpperInvariant();
        District = draft.District.Trim();
        (ApproxLatitude, ApproxLongitude) = ApproximateCoords.Round(draft.Latitude, draft.Longitude);
        UpdatedAt = now;

        return (titleChanged, priceDropped, oldPrice);
    }

    public Result AddPhoto(ListingPhoto photo, DateTimeOffset now)
    {
        if (Status is ListingStatus.Sold or ListingStatus.Removed)
        {
            return ListingsErrors.InvalidTransition;
        }

        if (Photos.Count >= MaxPhotos)
        {
            return ListingsErrors.PhotosLimit;
        }

        Photos.Add(photo with { Position = Photos.Count });
        UpdatedAt = now;
        return Result.Success();
    }

    public Result<ListingPhoto> RemovePhoto(Guid photoId, DateTimeOffset now)
    {
        if (Status is ListingStatus.Sold or ListingStatus.Removed)
        {
            return ListingsErrors.InvalidTransition;
        }

        var idx = Photos.FindIndex(p => p.Id == photoId);
        if (idx < 0)
        {
            return ListingsErrors.PhotoNotFound;
        }

        var removed = Photos[idx];
        Photos.RemoveAt(idx);
        ReindexPhotos();
        UpdatedAt = now;
        return removed;
    }

    public Result ReorderPhotos(IReadOnlyList<Guid> orderedIds, DateTimeOffset now)
    {
        if (orderedIds is null || orderedIds.Count != Photos.Count || orderedIds.Distinct().Count() != Photos.Count)
        {
            return ListingsErrors.PhotoNotFound;
        }

        var byId = Photos.ToDictionary(p => p.Id);
        var reordered = new List<ListingPhoto>(Photos.Count);
        for (var i = 0; i < orderedIds.Count; i++)
        {
            if (!byId.TryGetValue(orderedIds[i], out var photo))
            {
                return ListingsErrors.PhotoNotFound;
            }

            reordered.Add(photo with { Position = i });
        }

        Photos = reordered;
        UpdatedAt = now;
        return Result.Success();
    }

    public Result MarkUnderReview(DateTimeOffset now)
    {
        if (Status is ListingStatus.Sold or ListingStatus.Removed)
        {
            return ListingsErrors.InvalidTransition;
        }

        Status = ListingStatus.UnderReview;
        RejectionReason = null;
        UpdatedAt = now;
        return Result.Success();
    }

    public Result ApproveAndPublish(DateTimeOffset now, int validityDays = DefaultValidityDays)
    {
        if (Status is not (ListingStatus.Draft or ListingStatus.UnderReview or ListingStatus.Rejected or ListingStatus.Published))
        {
            return ListingsErrors.InvalidTransition;
        }

        Status = ListingStatus.Published;
        RejectionReason = null;
        PublishedAt ??= now;
        ExpiresAt ??= now.AddDays(validityDays);
        UpdatedAt = now;
        return Result.Success();
    }

    public Result Reject(string reason, DateTimeOffset now)
    {
        Status = ListingStatus.Rejected;
        RejectionReason = string.IsNullOrWhiteSpace(reason) ? "Anúncio não aprovado na análise." : reason.Trim();
        UpdatedAt = now;
        return Result.Success();
    }

    public Result Pause(DateTimeOffset now)
    {
        if (Status != ListingStatus.Published)
        {
            return ListingsErrors.InvalidTransition;
        }

        Status = ListingStatus.Paused;
        UpdatedAt = now;
        return Result.Success();
    }

    public Result Resume(DateTimeOffset now)
    {
        if (Status != ListingStatus.Paused)
        {
            return ListingsErrors.InvalidTransition;
        }

        if (ExpiresAt is { } exp && now >= exp)
        {
            Status = ListingStatus.Expired;
            UpdatedAt = now;
            return ListingsErrors.InvalidTransition;
        }

        Status = ListingStatus.Published;
        UpdatedAt = now;
        return Result.Success();
    }

    /// <summary>RN-CLS-02: renovar grátis 1 vez nos últimos 7 dias antes de vencer ou quando expirado.</summary>
    public Result RenewFree(DateTimeOffset now, int validityDays = DefaultValidityDays, int windowDays = 7)
    {
        if (Status is not (ListingStatus.Published or ListingStatus.Expired))
        {
            return ListingsErrors.InvalidTransition;
        }

        if (RenewCount >= 1)
        {
            return ListingsErrors.FreeRenewalExhausted;
        }

        if (Status == ListingStatus.Published && ExpiresAt is { } exp && now < exp.AddDays(-windowDays))
        {
            return ListingsErrors.RenewTooEarly;
        }

        Status = ListingStatus.Published;
        RenewCount++;
        ExpiresAt = now.AddDays(validityDays);
        ExpiringNotifiedAt = null;
        UpdatedAt = now;
        return Result.Success();
    }

    public Result MarkSold(Guid? buyerAccountId, DateTimeOffset now)
    {
        if (Status is not (ListingStatus.Published or ListingStatus.Paused))
        {
            return ListingsErrors.InvalidTransition;
        }

        Status = ListingStatus.Sold;
        SoldToAccountId = buyerAccountId;
        UpdatedAt = now;
        return Result.Success();
    }

    public void MarkExpiringNotified(DateTimeOffset now)
    {
        ExpiringNotifiedAt = now;
        UpdatedAt = now;
    }

    /// <summary>SPEC-ADS-001 (CA-ADS-02): subir ao topo por data e estender validade quando renovação grátis já foi usada ou expirou.</summary>
    public Result ApplyBump(DateTimeOffset now, int renewValidityDays = DefaultValidityDays)
    {
        if (Status is not (ListingStatus.Published or ListingStatus.Expired))
        {
            return ListingsErrors.InvalidTransition;
        }

        if (Status == ListingStatus.Expired || RenewCount >= 1)
        {
            Status = ListingStatus.Published;
            ExpiresAt = now.AddDays(renewValidityDays);
            ExpiringNotifiedAt = null;
        }

        PublishedAt = now;
        UpdatedAt = now;
        return Result.Success();
    }

    public void MarkExpired(DateTimeOffset now)
    {
        if (Status is ListingStatus.Published or ListingStatus.Paused)
        {
            Status = ListingStatus.Expired;
            UpdatedAt = now;
        }
    }

    public void Remove(DateTimeOffset now)
    {
        Status = ListingStatus.Removed;
        UpdatedAt = now;
    }

    private void ReindexPhotos()
    {
        for (var i = 0; i < Photos.Count; i++)
        {
            Photos[i] = Photos[i] with { Position = i };
        }
    }

    private static Dictionary<string, string> NormalizeAttributes(IReadOnlyDictionary<string, string>? attrs) =>
        attrs is null
            ? []
            : attrs.Where(kv => !string.IsNullOrWhiteSpace(kv.Key) && !string.IsNullOrWhiteSpace(kv.Value))
                .ToDictionary(kv => kv.Key.Trim(), kv => kv.Value.Trim(), StringComparer.OrdinalIgnoreCase);

    private static Result Validate(ListingDraft draft)
    {
        var title = draft.Title?.Trim() ?? string.Empty;
        if (title.Length is < 4 or > 100)
        {
            return ListingsErrors.TitleInvalid;
        }

        var desc = draft.Description?.Trim() ?? string.Empty;
        if (desc.Length is < 10 or > 2_000)
        {
            return ListingsErrors.DescriptionInvalid;
        }

        if (draft.PriceCents is < 0 or > MaxPriceCents)
        {
            return ListingsErrors.PriceInvalid;
        }

        if (string.IsNullOrWhiteSpace(draft.City) || string.IsNullOrWhiteSpace(draft.State) || draft.State.Trim().Length != 2 || string.IsNullOrWhiteSpace(draft.District))
        {
            return ListingsErrors.LocationInvalid;
        }

        return Result.Success();
    }
}

/// <summary>Favorito de anúncio com controle de aviso de queda de preço (SPEC-CLS-002, RN-CLS-05).</summary>
public sealed class ListingFavorite : Entity<Guid>
{
    private ListingFavorite()
    {
    }

    public Guid AccountId { get; private set; }

    public Guid ListingId { get; private set; }

    public long? LastNotifiedPriceCents { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public static ListingFavorite Create(Guid accountId, Guid listingId, DateTimeOffset now) => new()
    {
        Id = Ids.New(),
        AccountId = accountId,
        ListingId = listingId,
        CreatedAt = now,
    };

    public bool ShouldNotifyPriceDrop(long newPriceCents) =>
        LastNotifiedPriceCents is null || newPriceCents < LastNotifiedPriceCents.Value;

    public void MarkPriceNotified(long priceCents) => LastNotifiedPriceCents = priceCents;
}

/// <summary>Alerta de busca salva no Desapega (SPEC-CLS-002 RN-CLS2-04).</summary>
public sealed class SavedSearchAlert : Entity<Guid>
{
    public const int MaxActivePerAccount = 10;

    private SavedSearchAlert()
    {
    }

    public Guid AccountId { get; private set; }

    public string Name { get; private set; } = string.Empty;

    public string? QueryText { get; private set; }

    public Guid? CategoryId { get; private set; }

    public string? City { get; private set; }

    public string? State { get; private set; }

    public long? MinPriceCents { get; private set; }

    public long? MaxPriceCents { get; private set; }

    public string? Condition { get; private set; }

    public bool Active { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public static Result<SavedSearchAlert> Create(
        Guid accountId,
        string name,
        string? queryText,
        Guid? categoryId,
        string? city,
        string? state,
        long? minPriceCents,
        long? maxPriceCents,
        string? condition,
        DateTimeOffset now)
    {
        var trimmedName = name?.Trim() ?? string.Empty;
        var q = string.IsNullOrWhiteSpace(queryText) ? null : queryText.Trim();
        var c = string.IsNullOrWhiteSpace(city) ? null : city.Trim();
        var uf = string.IsNullOrWhiteSpace(state) ? null : state.Trim().ToUpperInvariant();
        var cond = string.IsNullOrWhiteSpace(condition) ? null : condition.Trim().ToLowerInvariant();

        if (trimmedName.Length is < 2 or > 80 || (q is null && categoryId is null && c is null))
        {
            return ListingsErrors.AlertInvalid;
        }

        if (minPriceCents < 0 || maxPriceCents < 0 || (minPriceCents.HasValue && maxPriceCents.HasValue && minPriceCents > maxPriceCents))
        {
            return ListingsErrors.PriceInvalid;
        }

        return new SavedSearchAlert
        {
            Id = Ids.New(),
            AccountId = accountId,
            Name = trimmedName,
            QueryText = q,
            CategoryId = categoryId,
            City = c,
            State = uf,
            MinPriceCents = minPriceCents,
            MaxPriceCents = maxPriceCents,
            Condition = cond,
            Active = true,
            CreatedAt = now,
        };
    }

    public bool Matches(Listing listing, string conditionName)
    {
        if (!Active || listing.OwnerAccountId == AccountId)
        {
            return false;
        }

        if (CategoryId is { } catId && listing.CategoryId != catId && listing.RootCategoryId != catId)
        {
            return false;
        }

        if (City is not null && !string.Equals(listing.City, City, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (State is not null && !string.Equals(listing.State, State, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (Condition is not null && !string.Equals(conditionName, Condition, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (MinPriceCents is { } min && (listing.PriceCents is null || listing.PriceCents < min))
        {
            return false;
        }

        if (MaxPriceCents is { } max && (listing.PriceCents is null || listing.PriceCents > max))
        {
            return false;
        }

        if (QueryText is not null)
        {
            var hay = ListingTextSimilarity.Normalize($"{listing.Title} {listing.Description}");
            var tokens = ListingTextSimilarity.Normalize(QueryText).Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (tokens.Any(tok => !hay.Contains(tok, StringComparison.Ordinal)))
            {
                return false;
            }
        }

        return true;
    }
}

/// <summary>Deduplicação de disparo de alerta salvo por anúncio (SPEC-CLS-002).</summary>
public sealed class SavedSearchMatch : Entity<Guid>
{
    private SavedSearchMatch()
    {
    }

    public Guid AlertId { get; private set; }

    public Guid ListingId { get; private set; }

    public DateTimeOffset NotifiedAt { get; private set; }

    public static SavedSearchMatch Record(Guid alertId, Guid listingId, DateTimeOffset now) => new()
    {
        Id = Ids.New(),
        AlertId = alertId,
        ListingId = listingId,
        NotifiedAt = now,
    };
}
