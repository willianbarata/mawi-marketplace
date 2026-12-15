namespace Mawi.Market.Web.Auth;

/// <summary>Nomes de claims emitidas pelo módulo Identity.</summary>
public static class MawiClaims
{
    public const string UserId = "sub";
    /// <summary>Uma claim por vendedor (loja ou perfil de vendedor PF) de que o usuário faz parte.</summary>
    public const string Seller = "seller";
    public const string Permission = "perm";
    public const string DeviceId = "device_id";

    /// <summary>Escopo do token: "platform" para a equipe da plataforma (backoffice).</summary>
    public const string Scope = "scope";

    /// <summary>Method of Authentication Reference: "mfa" quando autenticado com TOTP.</summary>
    public const string AuthenticationMethod = "amr";
    public const string MfaAuthenticationMethod = "mfa";

    /// <summary>Permissão curinga (operador administrador).</summary>
    public const string AllPermissions = "*";
}

public sealed class JwtOptions
{
    public const string Section = "Jwt";

    public string Issuer { get; set; } = "mawi-market";

    public string Audience { get; set; } = "mawi-market-api";

    /// <summary>Chave simétrica (mín. 32 bytes). Em produção vem do cofre de segredos.</summary>
    public string SigningKey { get; set; } = string.Empty;

    public int AccessTokenMinutes { get; set; } = 15;
}

/// <summary>Acesso da equipe MAWI (backoffice): exige escopo "platform" e 2FA.</summary>
public static class PlatformAdmin
{
    public const string Policy = "platform-admin";
    public const string Scope = "platform";

    public static TBuilder RequirePlatformAdmin<TBuilder>(this TBuilder builder)
        where TBuilder : Microsoft.AspNetCore.Builder.IEndpointConventionBuilder =>
        Microsoft.AspNetCore.Builder.AuthorizationEndpointConventionBuilderExtensions.RequireAuthorization(builder, Policy);
}
