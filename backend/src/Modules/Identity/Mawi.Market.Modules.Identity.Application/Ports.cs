using Mawi.Market.Modules.Identity.Domain;

namespace Mawi.Market.Modules.Identity.Application;

public sealed class IdentityOptions
{
    public const string Section = "Identity";

    /// <summary>RN-IDN-02: envios por número por hora.</summary>
    public int MaxOtpPerPhonePerHour { get; set; } = 5;

    /// <summary>RN-IDN-02: envios por IP por hora.</summary>
    public int MaxOtpPerIpPerHour { get; set; } = 20;

    /// <summary>"simulated" (desenvolvimento e testes) ou o provedor real, quando escolhido (SPEC-IDN-001 §9).</summary>
    public string OtpProvider { get; set; } = "simulated";

    /// <summary>Segredo do HMAC dos códigos. Em produção vem do cofre; vazio usa a chave do JWT.</summary>
    public string OtpPepper { get; set; } = string.Empty;
}

/// <summary>Geração e conferência de códigos e tokens de renovação (só hashes vão para o banco).</summary>
public interface IAuthSecrets
{
    string NewOtpCode();

    string HashOtp(string phone, string code);

    bool OtpMatches(string hash, string phone, string code);

    /// <summary>Segredo aleatório do token de renovação e o hash dele.</summary>
    (string Secret, string Hash) NewRefreshSecret();

    bool RefreshMatches(string hash, string secret);
}

public interface IOtpSender
{
    Task<OtpChannel> SendAsync(string phone, string code, CancellationToken cancellationToken);
}

public sealed record AccessToken(string Token, int ExpiresInSeconds);

public interface IAccessTokenIssuer
{
    Task<AccessToken> IssueAsync(Account account, Session session, CancellationToken cancellationToken);
}

/// <summary>Token de renovação no formato "{sessionId}.{segredo}".</summary>
public static class RefreshTokenFormat
{
    public static string Compose(SessionId id, string secret) => $"{id.Value:N}.{secret}";

    public static bool TryParse(string? token, out SessionId id, out string secret)
    {
        id = default;
        secret = string.Empty;
        var dot = token?.IndexOf('.', StringComparison.Ordinal) ?? -1;
        if (dot <= 0 || !Guid.TryParseExact(token![..dot], "N", out var guid) || dot == token.Length - 1)
        {
            return false;
        }

        id = new SessionId(guid);
        secret = token[(dot + 1)..];
        return true;
    }
}
