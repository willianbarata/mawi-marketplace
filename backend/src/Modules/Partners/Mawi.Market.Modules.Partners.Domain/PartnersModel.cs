using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Mawi.Market.Modules.Partners.Contracts;
using Mawi.Market.SharedKernel.Domain;
using Mawi.Market.SharedKernel.Results;

namespace Mawi.Market.Modules.Partners.Domain;

public static class PartnersErrors
{
    public static readonly Error NameInvalid = Error.Validation("partners.name_invalid", "Informe o nome da aplicação (2 a 80 caracteres).");
    public static readonly Error SlugInvalid = Error.Validation("partners.slug_invalid", "Identificador (slug) inválido: use letras minúsculas, números e hífen.");
    public static readonly Error SlugExists = Error.Conflict("partners.slug_exists", "Já existe uma aplicação parceira com este identificador.");
    public static readonly Error RedirectUrisInvalid = Error.Validation("partners.redirect_uris_invalid", "Informe ao menos uma Redirect URI válida (HTTPS obrigatório em produção).");
    public static readonly Error WebhookUrlInvalid = Error.Validation("partners.webhook_url_invalid", "URL de webhook inválida (HTTPS obrigatório em produção).");
    public static readonly Error ScopesInvalid = Error.Validation("partners.scopes_invalid", "Informe ao menos um escopo válido da API de Parceiros.");
    public static readonly Error ApplicationNotFound = Error.NotFound("partners.application_not_found", "Aplicação parceira não encontrada.");
    public static readonly Error ApplicationInactive = Error.Forbidden("partners.application_inactive", "Esta aplicação parceira está suspensa.");
    public static readonly Error InvalidClient = Error.Unauthorized("partners.invalid_client", "Credenciais da aplicação (client_id/client_secret) inválidas.");
    public static readonly Error RedirectUriMismatch = Error.Validation("partners.redirect_uri_mismatch", "redirect_uri não está cadastrada nesta aplicação.");
    public static readonly Error PkceRequired = Error.Validation("partners.pkce_required", "PKCE com code_challenge_method=S256 é obrigatório.");
    public static readonly Error InvalidGrant = Error.Validation("partners.invalid_grant", "Código de autorização ou refresh_token inválido, expirado ou já utilizado.");
    public static readonly Error GrantTypeUnsupported = Error.Validation("partners.unsupported_grant_type", "grant_type deve ser authorization_code ou refresh_token.");
    public static readonly Error RoleForbidden = Error.Forbidden("partners.role_forbidden", "Apenas o dono ou gerente da loja pode gerenciar integrações.");
    public static readonly Error ConnectionNotFound = Error.NotFound("partners.connection_not_found", "Integração não encontrada para esta loja.");
    public static readonly Error TokenInvalid = Error.Unauthorized("partners.token_invalid", "Token de parceiro inválido, expirado ou revogado.");
    public static readonly Error ScopeRequired = Error.Forbidden("partners.scope_required", "Este token não possui o escopo necessário para esta operação.");
    public static readonly Error DeliveryNotFound = Error.NotFound("partners.delivery_not_found", "Entrega de webhook não encontrada.");
    public static readonly Error DeliveryCannotRetry = Error.Conflict("partners.delivery_cannot_retry", "Esta entrega de webhook não pode ser reenviada no estado atual.");
}

/// <summary>Criptografia pura de domínio: hashes de token, PBKDF2 de client_secret, PKCE S256 e HMAC-SHA256.</summary>
public static partial class PartnerCrypto
{
    private const int Pbkdf2Iterations = 100_000;
    private const int SaltBytes = 16;
    private const int HashBytes = 32;

    public static string GenerateToken(string prefix, int randomBytes = 32)
    {
        var bytes = RandomNumberGenerator.GetBytes(randomBytes);
        return prefix + Base64UrlEncode(bytes);
    }

    public static string Sha256Hex(string input)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(input));
        return Convert.ToHexStringLower(hash);
    }

    public static string HashClientSecret(string secret)
    {
        var salt = RandomNumberGenerator.GetBytes(SaltBytes);
        var derived = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(secret), salt, Pbkdf2Iterations, HashAlgorithmName.SHA256, HashBytes);
        return $"v1${Convert.ToBase64String(salt)}${Convert.ToBase64String(derived)}";
    }

    public static bool VerifyClientSecret(string secret, string storedHash)
    {
        if (string.IsNullOrEmpty(secret) || string.IsNullOrEmpty(storedHash))
        {
            return false;
        }

        var parts = storedHash.Split('$');
        if (parts.Length != 3 || parts[0] != "v1")
        {
            return false;
        }

        try
        {
            var salt = Convert.FromBase64String(parts[1]);
            var expected = Convert.FromBase64String(parts[2]);
            var actual = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(secret), salt, Pbkdf2Iterations, HashAlgorithmName.SHA256, expected.Length);
            return CryptographicOperations.FixedTimeEquals(actual, expected);
        }
        catch (FormatException)
        {
            return false;
        }
    }

    public static bool IsValidCodeChallenge(string? challenge) =>
        !string.IsNullOrWhiteSpace(challenge) && challenge.Length is >= 43 and <= 128 && Base64UrlRegex().IsMatch(challenge);

    public static bool VerifyPkceS256(string? codeVerifier, string codeChallenge)
    {
        if (string.IsNullOrWhiteSpace(codeVerifier) || codeVerifier.Length is < 43 or > 128 || !PkceVerifierRegex().IsMatch(codeVerifier))
        {
            return false;
        }

        var computed = Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(codeVerifier)));
        var a = Encoding.ASCII.GetBytes(computed);
        var b = Encoding.ASCII.GetBytes(codeChallenge);
        return a.Length == b.Length && CryptographicOperations.FixedTimeEquals(a, b);
    }

    public static string SignWebhook(string secret, long timestampSeconds, string rawBody)
    {
        var payload = $"{timestampSeconds}.{rawBody}";
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
        var mac = hmac.ComputeHash(Encoding.UTF8.GetBytes(payload));
        return $"t={timestampSeconds},v1={Convert.ToHexStringLower(mac)}";
    }

    public static bool VerifyWebhookSignature(string secret, string headerValue, string rawBody, DateTimeOffset now, int toleranceSeconds = 300)
    {
        if (string.IsNullOrWhiteSpace(headerValue))
        {
            return false;
        }

        long? ts = null;
        string? sig = null;
        foreach (var part in headerValue.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (part.StartsWith("t=", StringComparison.Ordinal) && long.TryParse(part[2..], out var parsed))
            {
                ts = parsed;
            }
            else if (part.StartsWith("v1=", StringComparison.Ordinal))
            {
                sig = part[3..];
            }
        }

        if (ts is null || string.IsNullOrEmpty(sig))
        {
            return false;
        }

        if (Math.Abs(now.ToUnixTimeSeconds() - ts.Value) > toleranceSeconds)
        {
            return false;
        }

        var expectedHeader = SignWebhook(secret, ts.Value, rawBody);
        var expectedSig = expectedHeader[(expectedHeader.IndexOf("v1=", StringComparison.Ordinal) + 3)..];
        var a = Encoding.ASCII.GetBytes(sig.ToLowerInvariant());
        var b = Encoding.ASCII.GetBytes(expectedSig);
        return a.Length == b.Length && CryptographicOperations.FixedTimeEquals(a, b);
    }

    public static string Base64UrlEncode(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    [GeneratedRegex("^[A-Za-z0-9\\-_]+$")]
    private static partial Regex Base64UrlRegex();

    [GeneratedRegex("^[A-Za-z0-9\\-._~]+$")]
    private static partial Regex PkceVerifierRegex();
}

/// <summary>Recuo exponencial ao longo de 24 h para entrega de webhooks (RN-PRT-06).</summary>
public static class WebhookBackoff
{
    public static readonly int[] RetryDelaysMinutes = [1, 5, 15, 60, 180, 360, 780];

    public const int DefaultMaxAttempts = 8;

    public static DateTimeOffset? NextAttemptAfterFailure(int attemptCountJustFinished, int maxAttempts, DateTimeOffset now, DateTimeOffset expiresAt)
    {
        if (attemptCountJustFinished >= maxAttempts)
        {
            return null;
        }

        var idx = Math.Clamp(attemptCountJustFinished - 1, 0, RetryDelaysMinutes.Length - 1);
        var next = now.AddMinutes(RetryDelaysMinutes[idx]);
        return next <= expiresAt ? next : null;
    }
}

public static partial class PartnerUrlValidator
{
    public static bool IsValidUri(string? raw, bool allowHttpLocalhost)
    {
        if (string.IsNullOrWhiteSpace(raw) || raw.Length > 500 || !Uri.TryCreate(raw.Trim(), UriKind.Absolute, out var uri))
        {
            return false;
        }

        if (uri.Scheme == Uri.UriSchemeHttps)
        {
            return true;
        }

        return allowHttpLocalhost
            && uri.Scheme == Uri.UriSchemeHttp
            && (uri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase) || uri.Host == "127.0.0.1");
    }

    public static bool IsValidSlug(string? slug) =>
        !string.IsNullOrWhiteSpace(slug) && slug.Length is >= 2 and <= 60 && SlugRegex().IsMatch(slug);

    [GeneratedRegex("^[a-z0-9]+(?:-[a-z0-9]+)*$")]
    private static partial Regex SlugRegex();
}

/// <summary>Aplicação parceira cadastrada pela operação MAWI no Backoffice (SPEC-PRT-001).</summary>
public sealed class PartnerApplication : AggregateRoot<Guid>
{
    private PartnerApplication()
    {
    }

    private PartnerApplication(Guid id)
        : base(id)
    {
    }

    public string Name { get; private set; } = string.Empty;

    public string Slug { get; private set; } = string.Empty;

    public string? Description { get; private set; }

    public string ClientId { get; private set; } = string.Empty;

    public string ClientSecretHash { get; private set; } = string.Empty;

    public List<string> RedirectUris { get; private set; } = [];

    public List<string> AllowedScopes { get; private set; } = [];

    public string? WebhookUrl { get; private set; }

    public string WebhookSecret { get; private set; } = string.Empty;

    public string? PreviousWebhookSecret { get; private set; }

    public DateTimeOffset? PreviousWebhookSecretExpiresAt { get; private set; }

    public bool Active { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public static Result<(PartnerApplication App, string PlainClientSecret, string PlainWebhookSecret)> Create(
        string name,
        string slug,
        string? description,
        IReadOnlyList<string> redirectUris,
        IReadOnlyList<string> allowedScopes,
        string? webhookUrl,
        bool allowHttpLocalhost,
        DateTimeOffset now)
    {
        var check = ValidateFields(name, slug, redirectUris, allowedScopes, webhookUrl, allowHttpLocalhost);
        if (check.IsFailure)
        {
            return check.Error;
        }

        var clientId = PartnerCrypto.GenerateToken("mawi_app_", 12);
        var plainSecret = PartnerCrypto.GenerateToken("mawi_sec_", 32);
        var plainWebhookSecret = PartnerCrypto.GenerateToken("whsec_", 32);

        var app = new PartnerApplication(Ids.New())
        {
            Name = name.Trim(),
            Slug = slug.Trim().ToLowerInvariant(),
            Description = string.IsNullOrWhiteSpace(description) ? null : description.Trim(),
            ClientId = clientId,
            ClientSecretHash = PartnerCrypto.HashClientSecret(plainSecret),
            RedirectUris = redirectUris.Select(u => u.Trim()).Distinct(StringComparer.Ordinal).ToList(),
            AllowedScopes = allowedScopes.Select(s => s.Trim()).Distinct(StringComparer.Ordinal).ToList(),
            WebhookUrl = string.IsNullOrWhiteSpace(webhookUrl) ? null : webhookUrl.Trim(),
            WebhookSecret = plainWebhookSecret,
            Active = true,
            CreatedAt = now,
            UpdatedAt = now,
        };

        return (app, plainSecret, plainWebhookSecret);
    }

    public Result Update(
        string name,
        string? description,
        IReadOnlyList<string> redirectUris,
        IReadOnlyList<string> allowedScopes,
        string? webhookUrl,
        bool active,
        bool allowHttpLocalhost,
        DateTimeOffset now)
    {
        var check = ValidateFields(name, Slug, redirectUris, allowedScopes, webhookUrl, allowHttpLocalhost);
        if (check.IsFailure)
        {
            return check.Error;
        }

        Name = name.Trim();
        Description = string.IsNullOrWhiteSpace(description) ? null : description.Trim();
        RedirectUris = redirectUris.Select(u => u.Trim()).Distinct(StringComparer.Ordinal).ToList();
        AllowedScopes = allowedScopes.Select(s => s.Trim()).Distinct(StringComparer.Ordinal).ToList();
        WebhookUrl = string.IsNullOrWhiteSpace(webhookUrl) ? null : webhookUrl.Trim();
        Active = active;
        UpdatedAt = now;
        return Result.Success();
    }

    public string RotateClientSecret(DateTimeOffset now)
    {
        var plainSecret = PartnerCrypto.GenerateToken("mawi_sec_", 32);
        ClientSecretHash = PartnerCrypto.HashClientSecret(plainSecret);
        UpdatedAt = now;
        return plainSecret;
    }

    public string RotateWebhookSecret(DateTimeOffset now, int graceHours = 24)
    {
        PreviousWebhookSecret = WebhookSecret;
        PreviousWebhookSecretExpiresAt = now.AddHours(graceHours);
        WebhookSecret = PartnerCrypto.GenerateToken("whsec_", 32);
        UpdatedAt = now;
        return WebhookSecret;
    }

    public bool HasRedirectUri(string redirectUri) =>
        RedirectUris.Contains(redirectUri.Trim(), StringComparer.Ordinal);

    public Result<List<string>> ResolveRequestedScopes(IReadOnlyList<string> requested)
    {
        var list = (requested is { Count: > 0 } ? requested : AllowedScopes)
            .Select(s => s.Trim())
            .Where(s => !string.IsNullOrEmpty(s))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        if (list.Count == 0 || list.Any(s => !PartnerScopeNames.IsValid(s) || !AllowedScopes.Contains(s, StringComparer.Ordinal)))
        {
            return PartnersErrors.ScopesInvalid;
        }

        return list;
    }

    private static Result ValidateFields(
        string name,
        string slug,
        IReadOnlyList<string> redirectUris,
        IReadOnlyList<string> allowedScopes,
        string? webhookUrl,
        bool allowHttpLocalhost)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Trim().Length is < 2 or > 80)
        {
            return PartnersErrors.NameInvalid;
        }

        if (!PartnerUrlValidator.IsValidSlug(slug?.Trim().ToLowerInvariant()))
        {
            return PartnersErrors.SlugInvalid;
        }

        if (redirectUris is null || redirectUris.Count == 0 || redirectUris.Any(u => !PartnerUrlValidator.IsValidUri(u, allowHttpLocalhost)))
        {
            return PartnersErrors.RedirectUrisInvalid;
        }

        if (allowedScopes is null || allowedScopes.Count == 0 || allowedScopes.Any(s => !PartnerScopeNames.IsValid(s?.Trim() ?? string.Empty)))
        {
            return PartnersErrors.ScopesInvalid;
        }

        if (!string.IsNullOrWhiteSpace(webhookUrl) && !PartnerUrlValidator.IsValidUri(webhookUrl, allowHttpLocalhost))
        {
            return PartnersErrors.WebhookUrlInvalid;
        }

        return Result.Success();
    }
}

public enum StoreConnectionStatus
{
    Active = 0,
    Revoked = 1,
}

/// <summary>Vínculo consentido entre uma loja e uma aplicação parceira (RN-PRT-03/04, RN-INT-03).</summary>
public sealed class StoreConnection : AggregateRoot<Guid>, IOwnedBySeller
{
    private StoreConnection()
    {
    }

    private StoreConnection(Guid id)
        : base(id)
    {
    }

    public Guid ApplicationId { get; private set; }

    public Guid SellerId { get; private set; }

    public List<string> GrantedScopes { get; private set; } = [];

    public Guid AuthorizedByAccountId { get; private set; }

    public StoreConnectionStatus Status { get; private set; }

    public DateTimeOffset ConnectedAt { get; private set; }

    public DateTimeOffset? RevokedAt { get; private set; }

    public Guid? RevokedByAccountId { get; private set; }

    public static StoreConnection Create(Guid applicationId, Guid sellerId, IReadOnlyList<string> scopes, Guid authorizedBy, DateTimeOffset now) =>
        new(Ids.New())
        {
            ApplicationId = applicationId,
            SellerId = sellerId,
            GrantedScopes = scopes.Distinct(StringComparer.Ordinal).ToList(),
            AuthorizedByAccountId = authorizedBy,
            Status = StoreConnectionStatus.Active,
            ConnectedAt = now,
        };

    public void UpdateConsent(IReadOnlyList<string> scopes, Guid authorizedBy, DateTimeOffset now)
    {
        GrantedScopes = scopes.Distinct(StringComparer.Ordinal).ToList();
        AuthorizedByAccountId = authorizedBy;
        Status = StoreConnectionStatus.Active;
        ConnectedAt = now;
        RevokedAt = null;
        RevokedByAccountId = null;
    }

    public void Revoke(Guid? byAccountId, DateTimeOffset now)
    {
        if (Status == StoreConnectionStatus.Revoked)
        {
            return;
        }

        Status = StoreConnectionStatus.Revoked;
        RevokedAt = now;
        RevokedByAccountId = byAccountId;
    }

    public bool HasScope(string scope) =>
        Status == StoreConnectionStatus.Active && GrantedScopes.Contains(scope, StringComparer.Ordinal);
}

/// <summary>Código OAuth de uso único com PKCE S256 (TTL 5 min).</summary>
public sealed class OAuthAuthorizationCode : Entity<Guid>
{
    public const int LifetimeMinutes = 5;

    private OAuthAuthorizationCode()
    {
    }

    private OAuthAuthorizationCode(Guid id)
        : base(id)
    {
    }

    public Guid ApplicationId { get; private set; }

    public Guid SellerId { get; private set; }

    public Guid AccountId { get; private set; }

    public string CodeHash { get; private set; } = string.Empty;

    public string RedirectUri { get; private set; } = string.Empty;

    public List<string> Scopes { get; private set; } = [];

    public string CodeChallenge { get; private set; } = string.Empty;

    public string CodeChallengeMethod { get; private set; } = "S256";

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset ExpiresAt { get; private set; }

    public DateTimeOffset? UsedAt { get; private set; }

    public static (OAuthAuthorizationCode Entity, string PlainCode) Issue(
        Guid applicationId,
        Guid sellerId,
        Guid accountId,
        string redirectUri,
        IReadOnlyList<string> scopes,
        string codeChallenge,
        DateTimeOffset now)
    {
        var plain = PartnerCrypto.GenerateToken("mpac_", 32);
        var entity = new OAuthAuthorizationCode(Ids.New())
        {
            ApplicationId = applicationId,
            SellerId = sellerId,
            AccountId = accountId,
            CodeHash = PartnerCrypto.Sha256Hex(plain),
            RedirectUri = redirectUri.Trim(),
            Scopes = scopes.Distinct(StringComparer.Ordinal).ToList(),
            CodeChallenge = codeChallenge.Trim(),
            CodeChallengeMethod = "S256",
            CreatedAt = now,
            ExpiresAt = now.AddMinutes(LifetimeMinutes),
        };
        return (entity, plain);
    }

    public bool IsExpired(DateTimeOffset now) => now >= ExpiresAt;

    public void MarkUsed(DateTimeOffset now) => UsedAt = now;
}

/// <summary>Par de tokens opacos por loja com revogação instantânea (RN-INT-03).</summary>
public sealed class PartnerToken : Entity<Guid>, IOwnedBySeller
{
    public const int AccessLifetimeMinutes = 60;
    public const int RefreshLifetimeDays = 30;

    private PartnerToken()
    {
    }

    private PartnerToken(Guid id)
        : base(id)
    {
    }

    public Guid ConnectionId { get; private set; }

    public Guid ApplicationId { get; private set; }

    public Guid SellerId { get; private set; }

    public string AccessTokenHash { get; private set; } = string.Empty;

    public string RefreshTokenHash { get; private set; } = string.Empty;

    public List<string> Scopes { get; private set; } = [];

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset AccessExpiresAt { get; private set; }

    public DateTimeOffset RefreshExpiresAt { get; private set; }

    public DateTimeOffset? RevokedAt { get; private set; }

    public static (PartnerToken Entity, string PlainAccessToken, string PlainRefreshToken) Issue(
        StoreConnection connection,
        IReadOnlyList<string> scopes,
        DateTimeOffset now,
        int accessMinutes = AccessLifetimeMinutes,
        int refreshDays = RefreshLifetimeDays)
    {
        var access = PartnerCrypto.GenerateToken("mpat_", 32);
        var refresh = PartnerCrypto.GenerateToken("mprt_", 32);
        var entity = new PartnerToken(Ids.New())
        {
            ConnectionId = connection.Id,
            ApplicationId = connection.ApplicationId,
            SellerId = connection.SellerId,
            AccessTokenHash = PartnerCrypto.Sha256Hex(access),
            RefreshTokenHash = PartnerCrypto.Sha256Hex(refresh),
            Scopes = scopes.Distinct(StringComparer.Ordinal).ToList(),
            CreatedAt = now,
            AccessExpiresAt = now.AddMinutes(accessMinutes),
            RefreshExpiresAt = now.AddDays(refreshDays),
        };
        return (entity, access, refresh);
    }

    public bool IsAccessValid(DateTimeOffset now) => RevokedAt is null && now < AccessExpiresAt;

    public bool IsRefreshValid(DateTimeOffset now) => RevokedAt is null && now < RefreshExpiresAt;

    public void Revoke(DateTimeOffset now) => RevokedAt ??= now;
}

public enum WebhookDeliveryStatus
{
    Pending = 0,
    Delivered = 1,
    Failed = 2,
    Cancelled = 3,
}

public sealed record WebhookAttemptLog(
    int AttemptNumber,
    DateTimeOffset AttemptedAt,
    int? HttpStatus,
    int DurationMs,
    string? ResponseSnippet,
    string? ErrorMessage,
    bool Succeeded);

/// <summary>Entrega de webhook assinada com HMAC-SHA256 e recuo exponencial de 24 h (RN-PRT-06).</summary>
public sealed class WebhookDelivery : AggregateRoot<Guid>, IOwnedBySeller
{
    private WebhookDelivery()
    {
    }

    private WebhookDelivery(Guid id)
        : base(id)
    {
    }

    public Guid ConnectionId { get; private set; }

    public Guid ApplicationId { get; private set; }

    public Guid SellerId { get; private set; }

    public string EventType { get; private set; } = string.Empty;

    public Guid EventId { get; private set; }

    public Guid? ReferenceOrderId { get; private set; }

    public string TargetUrl { get; private set; } = string.Empty;

    public string PayloadJson { get; private set; } = string.Empty;

    public WebhookDeliveryStatus Status { get; private set; }

    public int AttemptCount { get; private set; }

    public int MaxAttempts { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? NextAttemptAt { get; private set; }

    public DateTimeOffset ExpiresAt { get; private set; }

    public DateTimeOffset? DeliveredAt { get; private set; }

    public int? LastHttpStatus { get; private set; }

    public string? LastError { get; private set; }

    public List<WebhookAttemptLog> Attempts { get; private set; } = [];

    public static WebhookDelivery Enqueue(
        StoreConnection connection,
        string eventType,
        Guid eventId,
        Guid? referenceOrderId,
        string targetUrl,
        string payloadJson,
        DateTimeOffset now,
        int maxAttempts = WebhookBackoff.DefaultMaxAttempts) =>
        new(Ids.New())
        {
            ConnectionId = connection.Id,
            ApplicationId = connection.ApplicationId,
            SellerId = connection.SellerId,
            EventType = eventType,
            EventId = eventId,
            ReferenceOrderId = referenceOrderId,
            TargetUrl = targetUrl,
            PayloadJson = payloadJson,
            Status = WebhookDeliveryStatus.Pending,
            AttemptCount = 0,
            MaxAttempts = Math.Clamp(maxAttempts, 1, 12),
            CreatedAt = now,
            NextAttemptAt = now,
            ExpiresAt = now.AddHours(24),
        };

    public void RecordSuccess(int httpStatus, int durationMs, string? responseSnippet, DateTimeOffset now)
    {
        AttemptCount++;
        LastHttpStatus = httpStatus;
        LastError = null;
        DeliveredAt = now;
        NextAttemptAt = null;
        Status = WebhookDeliveryStatus.Delivered;
        Attempts.Add(new WebhookAttemptLog(AttemptCount, now, httpStatus, durationMs, TrimSnippet(responseSnippet), null, true));
    }

    public void RecordFailure(int? httpStatus, int durationMs, string? responseSnippet, string? errorMessage, DateTimeOffset now)
    {
        AttemptCount++;
        LastHttpStatus = httpStatus;
        LastError = TrimSnippet(errorMessage ?? (httpStatus is { } s ? $"HTTP {s}" : "Erro de rede"));
        Attempts.Add(new WebhookAttemptLog(AttemptCount, now, httpStatus, durationMs, TrimSnippet(responseSnippet), LastError, false));

        var next = WebhookBackoff.NextAttemptAfterFailure(AttemptCount, MaxAttempts, now, ExpiresAt);
        if (next is { } scheduled)
        {
            Status = WebhookDeliveryStatus.Pending;
            NextAttemptAt = scheduled;
        }
        else
        {
            Status = WebhookDeliveryStatus.Failed;
            NextAttemptAt = null;
        }
    }

    public void Cancel()
    {
        if (Status == WebhookDeliveryStatus.Pending)
        {
            Status = WebhookDeliveryStatus.Cancelled;
            NextAttemptAt = null;
        }
    }

    public Result ScheduleManualRetry(DateTimeOffset now)
    {
        if (Status is not (WebhookDeliveryStatus.Failed or WebhookDeliveryStatus.Pending))
        {
            return PartnersErrors.DeliveryCannotRetry;
        }

        Status = WebhookDeliveryStatus.Pending;
        MaxAttempts = Math.Max(MaxAttempts, AttemptCount + 1);
        ExpiresAt = now.AddHours(24);
        NextAttemptAt = now;
        return Result.Success();
    }

    private static string? TrimSnippet(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var trimmed = text.Trim();
        return trimmed.Length <= 300 ? trimmed : trimmed[..300];
    }
}
