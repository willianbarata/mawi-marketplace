using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Mawi.Market.Application.Events;
using Mawi.Market.Application.Messaging;
using Mawi.Market.Modules.Audit.Contracts;
using Mawi.Market.Modules.Geo.Contracts;
using Mawi.Market.Modules.Sellers.Application;
using Mawi.Market.Modules.Sellers.Contracts;
using Mawi.Market.Modules.Sellers.Domain;
using Mawi.Market.Modules.Sellers.Infrastructure.Persistence;
using Mawi.Market.SharedKernel.Results;
using Mawi.Market.SharedKernel.Time;
using Mawi.Market.SharedKernel.ValueObjects;

namespace Mawi.Market.Modules.Sellers.Infrastructure;

/// <summary>
/// Consulta de CNPJ SIMULADA (desenvolvimento e testes). Raiz 11111111 = "baixada" (CA-SEL-03); raiz 22222222 = não
/// existe; qualquer outro CNPJ válido = ativo, com nome fictício.
/// </summary>
public sealed class SimulatedCnpjLookup : ICnpjLookup
{
    public const string InactiveRoot = "11111111";
    public const string UnknownRoot = "22222222";

    private static readonly int[] Weights1 = [5, 4, 3, 2, 9, 8, 7, 6, 5, 4, 3, 2];
    private static readonly int[] Weights2 = [6, 5, 4, 3, 2, 9, 8, 7, 6, 5, 4, 3, 2];

    private readonly Dictionary<string, CnpjLookupResult> _known = new(StringComparer.Ordinal);

    /// <summary>Monta um CNPJ válido a partir das 12 primeiras posições (calcula os dígitos verificadores).</summary>
    public static string Make(string first12)
    {
        var dv1 = Digit(first12, Weights1);
        var dv2 = Digit(first12 + dv1, Weights2);
        return $"{first12}{dv1}{dv2}";
    }

    /// <summary>Cadastra uma empresa fictícia com dados próprios (dados de demonstração).</summary>
    public void Register(string cnpj, CnpjLookupResult result) => _known[cnpj] = result;

    public Task<CnpjLookupResult?> LookupAsync(Cnpj cnpj, CancellationToken cancellationToken)
    {
        if (_known.TryGetValue(cnpj.Value, out var known))
        {
            return Task.FromResult<CnpjLookupResult?>(known);
        }

        var root = cnpj.Value[..8];
        if (root == UnknownRoot)
        {
            return Task.FromResult<CnpjLookupResult?>(null);
        }

        var company = new CompanyRecord($"Empresa Simulada {root} LTDA", null, "5611201", root != InactiveRoot);
        return Task.FromResult<CnpjLookupResult?>(new CnpjLookupResult(company, null, null));
    }

    private static int Digit(string value, int[] weights)
    {
        var sum = 0;
        for (var i = 0; i < weights.Length; i++)
        {
            sum += (value[i] - '0') * weights[i];
        }

        var rest = sum % 11;
        return rest < 2 ? 0 : 11 - rest;
    }
}

/// <summary>Consulta pública na BrasilAPI (piloto, RN-SEL-05).</summary>
internal sealed class BrasilApiCnpjLookup(HttpClient http, ILogger<BrasilApiCnpjLookup> logger) : ICnpjLookup
{
    public async Task<CnpjLookupResult?> LookupAsync(Cnpj cnpj, CancellationToken cancellationToken)
    {
        using var response = await http.GetAsync($"api/cnpj/v1/{cnpj.Value}", cancellationToken);
        if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.BadRequest)
        {
            return null;
        }

        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<BrasilApiCompany>(cancellationToken);
        if (body is null)
        {
            return null;
        }

        var company = new CompanyRecord(
            body.LegalName ?? cnpj.Formatted,
            string.IsNullOrWhiteSpace(body.TradeName) ? null : body.TradeName,
            body.Cnae?.ToString(System.Globalization.CultureInfo.InvariantCulture),
            string.Equals(body.Situation, "ATIVA", StringComparison.OrdinalIgnoreCase));
        var address = Address.Create(body.ZipCode, body.Street, body.Number, body.District, body.City, body.State, body.Complement);
        if (address.IsFailure)
        {
            logger.LogInformation("Endereço da Receita incompleto para o CNPJ final {Suffix}", cnpj.Value[^4..]);
        }

        return new CnpjLookupResult(company, address.IsSuccess ? address.Value : null, body.Phone);
    }

    private sealed record BrasilApiCompany(
        [property: JsonPropertyName("razao_social")] string? LegalName,
        [property: JsonPropertyName("nome_fantasia")] string? TradeName,
        [property: JsonPropertyName("cnae_fiscal")] long? Cnae,
        [property: JsonPropertyName("descricao_situacao_cadastral")] string? Situation,
        [property: JsonPropertyName("cep")] string? ZipCode,
        [property: JsonPropertyName("logradouro")] string? Street,
        [property: JsonPropertyName("numero")] string? Number,
        [property: JsonPropertyName("complemento")] string? Complement,
        [property: JsonPropertyName("bairro")] string? District,
        [property: JsonPropertyName("municipio")] string? City,
        [property: JsonPropertyName("uf")] string? State,
        [property: JsonPropertyName("ddd_telefone_1")] string? Phone);
}

internal sealed class SellerDirectory(SellersDbContext db, IClock clock, ICityDirectory cities) : ISellerDirectory
{
    public async Task<VisibleSellerRef?> FindVisibleBySlugAsync(string slug, CancellationToken cancellationToken)
    {
        var seller = await db.Sellers.AsNoTracking().SingleOrDefaultAsync(s => s.Slug == slug, cancellationToken);
        if (seller is not { IsApproved: true, Address: { } address }
            || await cities.FindByNameAsync(address.City, address.State, cancellationToken) is not { IsOpen: true })
        {
            return null;
        }

        return new VisibleSellerRef(
            seller.Id.Value,
            seller.Slug,
            seller.TradeName,
            address.City,
            address.State,
            seller.PublicPhone,
            Map.PublicFileUrl(seller.LogoKey),
            Map.PublicFileUrl(seller.LogoThumbKey),
            Map.PublicFileUrl(seller.CoverKey),
            Map.PublicFileUrl(seller.CoverThumbKey),
            $"{address.Street}, {address.Number} - {address.District}");
    }

    public async Task<VisibleSellerRef?> FindVisibleAsync(Guid sellerId, CancellationToken cancellationToken)
    {
        var id = new SellerId(sellerId);
        var seller = await db.Sellers.AsNoTracking().SingleOrDefaultAsync(s => s.Id == id, cancellationToken);
        if (seller is not { IsApproved: true, Address: { } address }
            || await cities.FindByNameAsync(address.City, address.State, cancellationToken) is not { IsOpen: true })
        {
            return null;
        }

        return new VisibleSellerRef(
            seller.Id.Value,
            seller.Slug,
            seller.TradeName,
            address.City,
            address.State,
            seller.PublicPhone,
            Map.PublicFileUrl(seller.LogoKey),
            Map.PublicFileUrl(seller.LogoThumbKey),
            Map.PublicFileUrl(seller.CoverKey),
            Map.PublicFileUrl(seller.CoverThumbKey),
            $"{address.Street}, {address.Number} - {address.District}");
    }

    public async Task<string?> GetRoleAsync(Guid sellerId, Guid accountId, CancellationToken cancellationToken)
    {
        var id = new SellerId(sellerId);
        var role = await db.Memberships.Where(m => m.SellerId == id && m.AccountId == accountId).Select(m => (SellerRole?)m.Role).SingleOrDefaultAsync(cancellationToken);
        return role is { } r ? Map.Role(r) : null;
    }

    public async Task<IReadOnlyList<Guid>> MembersWithRoleAsync(Guid sellerId, string role, CancellationToken cancellationToken)
    {
        var id = new SellerId(sellerId);
        if (Map.ParseRole(role) is not { } parsed)
        {
            return [];
        }

        return await db.Memberships.Where(m => m.SellerId == id && m.Role == parsed).Select(m => m.AccountId).ToListAsync(cancellationToken);
    }

    public Task<bool> IsMemberAsync(Guid sellerId, Guid accountId, CancellationToken cancellationToken) =>
        db.Memberships.AnyAsync(m => m.SellerId == new SellerId(sellerId) && m.AccountId == accountId, cancellationToken);

    public async Task<IReadOnlyList<Guid>> SellerIdsForAccountAsync(Guid accountId, CancellationToken cancellationToken) =>
        await db.Memberships.Where(m => m.AccountId == accountId).OrderBy(m => m.JoinedAt).Select(m => m.SellerId.Value).ToListAsync(cancellationToken);

    public Task<bool> HasValidLicenseAsync(Guid sellerId, string licenseType, CancellationToken cancellationToken)
    {
        var today = DateOnly.FromDateTime(clock.UtcNow.ToOffset(TimeSpan.FromHours(-3)).DateTime);
        var id = new SellerId(sellerId);
        return db.Licenses.AnyAsync(l => l.SellerId == id && l.Type == licenseType && l.Status == LicenseStatus.Valid && l.ValidUntil > today, cancellationToken);
    }

    public Task<bool> IsApprovedAsync(Guid sellerId, CancellationToken cancellationToken)
    {
        var id = new SellerId(sellerId);
        return db.Sellers.AnyAsync(s => s.Id == id && s.Status == SellerStatus.Approved, cancellationToken);
    }

    public Task<bool> IsOwnerAsync(Guid sellerId, Guid accountId, CancellationToken cancellationToken)
    {
        var id = new SellerId(sellerId);
        return db.Memberships.AnyAsync(m => m.SellerId == id && m.AccountId == accountId && m.Role == SellerRole.Owner, cancellationToken);
    }

    public Task<bool> CanEditStoreAsync(Guid sellerId, Guid accountId, CancellationToken cancellationToken)
    {
        var id = new SellerId(sellerId);
        return db.Memberships.AnyAsync(m => m.SellerId == id && m.AccountId == accountId && (m.Role == SellerRole.Owner || m.Role == SellerRole.Manager), cancellationToken);
    }

    public async Task<(string City, string State)?> GetCityAsync(Guid sellerId, CancellationToken cancellationToken)
    {
        var id = new SellerId(sellerId);
        var seller = await db.Sellers.AsNoTracking().SingleOrDefaultAsync(s => s.Id == id, cancellationToken);
        return seller?.Address is { } a ? (a.City, a.State) : null;
    }
}

/// <summary>Estado da loja para o catálogo e os pedidos (SPEC-SEL-002).</summary>
internal sealed class StoreAvailability(SellersDbContext db, ISellerDirectory directory, IClock clock, IAuditTrail audit, IEventBus bus) : IStoreAvailability
{
    public async Task<StoreStatusRef> GetStatusAsync(Guid sellerId, CancellationToken cancellationToken)
    {
        var id = new SellerId(sellerId);
        var seller = await db.Sellers.AsNoTracking().SingleOrDefaultAsync(s => s.Id == id, cancellationToken);
        if (seller is null)
        {
            return new StoreStatusRef(StoreStates.Closed, null);
        }

        var visible = await directory.FindVisibleAsync(sellerId, cancellationToken) is not null;
        var status = Hours.Effective(seller, visible, clock.UtcNow);
        return new StoreStatusRef(Hours.State(status.State), status.Until);
    }

    public async Task PauseAutomaticallyAsync(Guid sellerId, int minutes, string reason, CancellationToken cancellationToken)
    {
        var id = new SellerId(sellerId);
        var seller = await db.Sellers.SingleOrDefaultAsync(s => s.Id == id, cancellationToken);
        var now = clock.UtcNow;
        if (seller is null || seller.Pause(null, minutes, now).IsFailure)
        {
            return;
        }

        audit.Record(new AuditChange(sellerId, "seller", sellerId, "seller.paused_automatically", null, new Dictionary<string, string?> { ["reason"] = reason, ["minutes"] = minutes.ToString(System.Globalization.CultureInfo.InvariantCulture) }));
        bus.Publish(new StorePausedIntegrationEvent(sellerId, reason, seller.PausedUntil, Automatic: true));
        await db.SaveChangesAsync(cancellationToken);
    }
}

/// <summary>Controle de abrir/fechar/pausar loja via API de Parceiros (SPEC-PRT-001, escopo <c>store:write</c>).</summary>
internal sealed class SellerPartnerGateway(SellersDbContext db, ISellerDirectory directory, IClock clock, IAuditTrail audit, IEventBus bus) : ISellerPartnerGateway
{
    public async Task<Result<StoreStatusRef>> SetStatusAsync(Guid sellerId, string action, int? pauseMinutes, string? reason, CancellationToken cancellationToken)
    {
        var id = new SellerId(sellerId);
        var seller = await db.Sellers.SingleOrDefaultAsync(s => s.Id == id, cancellationToken);
        if (seller is null)
        {
            return SellerErrors.NotFound;
        }

        var now = clock.UtcNow;
        var normalized = (action ?? string.Empty).Trim().ToLowerInvariant();
        switch (normalized)
        {
            case "open":
            case "reopen":
                seller.Reopen();
                audit.Record(new AuditChange(sellerId, "seller", sellerId, "seller.reopened_by_partner"));
                break;
            case "resume":
                seller.Resume();
                audit.Record(new AuditChange(sellerId, "seller", sellerId, "seller.resumed_by_partner"));
                break;
            case "close":
                seller.CloseNow(Guid.Empty, now);
                audit.Record(new AuditChange(sellerId, "seller", sellerId, "seller.closed_by_partner"));
                break;
            case "pause":
                var minutes = pauseMinutes ?? 30;
                var paused = seller.Pause(null, minutes, now);
                if (paused.IsFailure)
                {
                    return paused.Error;
                }

                var pauseReason = string.IsNullOrWhiteSpace(reason) ? "Pausada via API de Parceiros" : reason.Trim();
                audit.Record(new AuditChange(sellerId, "seller", sellerId, "seller.paused_by_partner", null, new Dictionary<string, string?> { ["reason"] = pauseReason, ["minutes"] = minutes.ToString(System.Globalization.CultureInfo.InvariantCulture) }));
                bus.Publish(new StorePausedIntegrationEvent(sellerId, pauseReason, seller.PausedUntil, Automatic: false));
                break;
            default:
                return Error.Validation("sellers.invalid_status_action", "Ação inválida. Use: open, close, pause ou resume.");
        }

        await db.SaveChangesAsync(cancellationToken);
        var visible = await directory.FindVisibleAsync(sellerId, cancellationToken) is not null;
        var effective = Hours.Effective(seller, visible, now);
        return new StoreStatusRef(Hours.State(effective.State), effective.Until);
    }
}

/// <summary>Rotina diária de vencimento de licenças (RN-SEL-01).</summary>
internal sealed class LicenseExpirationJob(IServiceScopeFactory scopes, ILogger<LicenseExpirationJob> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromHours(24));
        do
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var result = await scope.ServiceProvider.GetRequiredService<IDispatcher>().Send(new CheckLicenseExpirationsCommand(), stoppingToken);
                logger.LogInformation("Licenças verificadas em {Count} lojas", result.IsSuccess ? result.Value : 0);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Falha na rotina de licenças");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
