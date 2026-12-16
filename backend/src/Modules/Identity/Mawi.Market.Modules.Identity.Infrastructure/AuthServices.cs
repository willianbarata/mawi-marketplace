using System.Collections.Concurrent;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Mawi.Market.Modules.Identity.Application;
using Mawi.Market.Modules.Identity.Contracts;
using Mawi.Market.Modules.Identity.Domain;
using Mawi.Market.Modules.Identity.Infrastructure.Persistence;
using Mawi.Market.Modules.Sellers.Contracts;
using Mawi.Market.Web.Auth;

namespace Mawi.Market.Modules.Identity.Infrastructure;

internal sealed class AuthSecrets(IdentityOptions identity, IOptions<JwtOptions> jwt) : IAuthSecrets
{
    private readonly byte[] _pepper = Encoding.UTF8.GetBytes(string.IsNullOrEmpty(identity.OtpPepper) ? jwt.Value.SigningKey : identity.OtpPepper);

    public string NewOtpCode() => RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6", System.Globalization.CultureInfo.InvariantCulture);

    public string HashOtp(string phone, string code) =>
        Convert.ToBase64String(HMACSHA256.HashData(_pepper, Encoding.UTF8.GetBytes($"{phone}:{code}")));

    public bool OtpMatches(string hash, string phone, string code) =>
        CryptographicOperations.FixedTimeEquals(Convert.FromBase64String(hash), Convert.FromBase64String(HashOtp(phone, code)));

    public (string Secret, string Hash) NewRefreshSecret()
    {
        var secret = Base64Url(RandomNumberGenerator.GetBytes(32));
        return (secret, HashRefresh(secret));
    }

    public bool RefreshMatches(string hash, string secret) =>
        CryptographicOperations.FixedTimeEquals(Convert.FromBase64String(hash), Convert.FromBase64String(HashRefresh(secret)));

    private static string HashRefresh(string secret) => Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(secret)));

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}

/// <summary>JWT de acesso curto (RN-IDN-05). No app do parceiro leva as lojas de que a conta é membro (RN-SEL-06).</summary>
internal sealed class JwtAccessTokenIssuer(IOptions<JwtOptions> options, IServiceScopeFactory scopes) : IAccessTokenIssuer
{
    public const string SessionClaim = "sid";
    public const string AppClaim = "app";

    public async Task<AccessToken> IssueAsync(Account account, Session session, CancellationToken cancellationToken)
    {
        var jwt = options.Value;
        var claims = new List<Claim>
        {
            new(MawiClaims.UserId, account.Id.Value.ToString()),
            new(SessionClaim, session.Id.Value.ToString()),
            new(AppClaim, session.App),
            new(MawiClaims.DeviceId, session.DeviceId),
        };

        // Permissões de operador só valem no backoffice; lá a sessão é OTP + aparelho confirmado (RN-IDN-03).
        if (session.App == ClientApps.Backoffice && account.Permissions.Count > 0)
        {
            claims.AddRange(account.Permissions.Select(p => new Claim(MawiClaims.Permission, p)));
            claims.Add(new Claim(MawiClaims.Scope, PlatformAdmin.Scope));
            claims.Add(new Claim(MawiClaims.AuthenticationMethod, MawiClaims.MfaAuthenticationMethod));
        }

        // Lojas só no Parceiro e no Entregador (entregador da loja, SPEC-DLV-001): o app do consumidor não age em nome de loja.
        if (session.App is ClientApps.Partner or ClientApps.Courier)
        {
            await using var scope = scopes.CreateAsyncScope();
            var sellers = await scope.ServiceProvider.GetRequiredService<ISellerDirectory>().SellerIdsForAccountAsync(account.Id.Value, cancellationToken);
            claims.AddRange(sellers.Select(id => new Claim(MawiClaims.Seller, id.ToString())));
        }

        var lifetime = TimeSpan.FromMinutes(jwt.AccessTokenMinutes);
        var token = new JwtSecurityToken(
            jwt.Issuer,
            jwt.Audience,
            claims,
            expires: DateTime.UtcNow.Add(lifetime),
            signingCredentials: new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt.SigningKey)), SecurityAlgorithms.HmacSha256));
        return new AccessToken(new JwtSecurityTokenHandler().WriteToken(token), (int)lifetime.TotalSeconds);
    }
}

/// <summary>
/// Envio SIMULADO de códigos, para desenvolvimento e testes: guarda o último código por telefone em memória e
/// registra no log. Nunca é registrado em produção (IdentityModule recusa subir).
/// </summary>
public sealed class SimulatedOtpOutbox
{
    private readonly ConcurrentDictionary<string, string> _codes = new();

    public void Put(string phone, string code) => _codes[phone] = code;

    public string? LastCodeFor(string phone) =>
        Mawi.Market.SharedKernel.ValueObjects.Phone.Create(phone) is { IsSuccess: true } p && _codes.TryGetValue(p.Value.Value, out var code) ? code : null;
}

internal sealed class SimulatedOtpSender(SimulatedOtpOutbox outbox, ILogger<SimulatedOtpSender> logger) : IOtpSender
{
    public Task<OtpChannel> SendAsync(string phone, string code, CancellationToken cancellationToken)
    {
        outbox.Put(phone, code);
        logger.LogInformation("[OTP simulado] código {Code} para o telefone final {Suffix}", code, phone[^4..]);
        return Task.FromResult(OtpChannel.WhatsApp);
    }
}

/// <summary>Consultas de conta para outros módulos: só nome e telefone mascarado (LGPD, minimização).</summary>
internal sealed class AccountDirectory(IdentityDbContext db) : IAccountDirectory
{
    public Task<string?> GetPhoneAsync(Guid accountId, CancellationToken cancellationToken)
    {
        var id = new AccountId(accountId);
        return db.Accounts.Where(a => a.Id == id && a.Status == AccountStatus.Active).Select(a => a.Phone).SingleOrDefaultAsync(cancellationToken);
    }

    public Task<DateOnly?> GetBirthDateAsync(Guid accountId, CancellationToken cancellationToken)
    {
        var id = new AccountId(accountId);
        return db.Accounts.Where(a => a.Id == id).Select(a => a.BirthDate).SingleOrDefaultAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<AccountSummary>> GetSummariesAsync(IReadOnlyCollection<Guid> accountIds, CancellationToken cancellationToken)
    {
        var ids = accountIds.Select(i => new AccountId(i)).ToList();
        var rows = await db.Accounts.Where(a => ids.Contains(a.Id)).Select(a => new { a.Id, a.Name, a.Phone }).ToListAsync(cancellationToken);
        return rows.Select(r => new AccountSummary(r.Id.Value, r.Name, r.Phone is null ? null : PublishIdentityEvents.MaskPhone(r.Phone))).ToList();
    }

    public async Task<Guid?> FindByPhoneAsync(string phone, CancellationToken cancellationToken)
    {
        var ids = await db.Accounts.Where(a => a.Phone == phone).Select(a => a.Id).Take(1).ToListAsync(cancellationToken);
        return ids.Count == 0 ? null : ids[0].Value;
    }

    public Task<bool> HasValidCpfAsync(Guid accountId, CancellationToken cancellationToken)
    {
        var id = new AccountId(accountId);
        return db.Accounts.AnyAsync(a => a.Id == id && a.Status == AccountStatus.Active && a.Cpf != null && a.Cpf != "", cancellationToken);
    }
}

/// <summary>Implementação padrão permissiva de <see cref="IBanRegistry"/> (substituída pelo módulo <c>trust</c>).</summary>
internal sealed class DefaultBanRegistry : IBanRegistry
{
    public Task<bool> IsPhoneBannedAsync(string normalizedPhone, CancellationToken cancellationToken) => Task.FromResult(false);

    public Task<bool> IsCpfBannedAsync(string normalizedCpf, CancellationToken cancellationToken) => Task.FromResult(false);

    public Task<bool> IsDeviceBannedAsync(string deviceId, CancellationToken cancellationToken) => Task.FromResult(false);
}

internal sealed class AccountEnforcementService(IdentityDbContext db, Mawi.Market.Application.Messaging.IDispatcher dispatcher) : IAccountEnforcement
{
    public async Task<AccountEnforcementSnapshot?> GetSnapshotAsync(Guid accountId, CancellationToken cancellationToken)
    {
        var id = new AccountId(accountId);
        var account = await db.Accounts.AsNoTracking().SingleOrDefaultAsync(a => a.Id == id, cancellationToken);
        if (account is null)
        {
            return null;
        }

        var devices = await db.Sessions.AsNoTracking()
            .Where(s => s.AccountId == id)
            .OrderByDescending(s => s.LastSeenAt)
            .Select(s => s.DeviceId)
            .Distinct()
            .Take(20)
            .ToListAsync(cancellationToken);

        return new AccountEnforcementSnapshot(account.Id.Value, account.Phone, account.Cpf, devices);
    }

    public async Task<bool> BlockByTrustAsync(Guid accountId, string reason, CancellationToken cancellationToken)
    {
        var res = await dispatcher.Send(new BlockAccountCommand(accountId, reason), cancellationToken);
        return res.IsSuccess;
    }

    public async Task<bool> UnblockByTrustAsync(Guid accountId, CancellationToken cancellationToken)
    {
        var res = await dispatcher.Send(new UnblockAccountCommand(accountId), cancellationToken);
        return res.IsSuccess;
    }
}
