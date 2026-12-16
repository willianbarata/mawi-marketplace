using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Mawi.Market.Application.Messaging;
using Mawi.Market.Modules.Partners.Application;
using Mawi.Market.Modules.Partners.Contracts;
using Mawi.Market.Modules.Partners.Domain;
using Mawi.Market.Modules.Partners.Infrastructure.Persistence;

namespace Mawi.Market.Modules.Partners.Infrastructure;

internal sealed class PartnerContext : IPartnerContext, IPartnerContextSetter
{
    public PartnerPrincipal? Current { get; private set; }

    public PartnerPrincipal Require() =>
        Current ?? throw new InvalidOperationException("PartnerPrincipal não foi resolvido nesta requisição.");

    public void Set(PartnerPrincipal principal) => Current = principal;
}

internal sealed class PartnersStore(PartnersDbContext db) : IPartnersStore
{
    public async Task<IReadOnlyList<PartnerApplication>> ListApplicationsAsync(CancellationToken cancellationToken) =>
        await db.Applications.OrderByDescending(a => a.CreatedAt).ToListAsync(cancellationToken);

    public Task<PartnerApplication?> GetApplicationAsync(Guid id, CancellationToken cancellationToken) =>
        db.Applications.SingleOrDefaultAsync(a => a.Id == id, cancellationToken);

    public Task<PartnerApplication?> FindApplicationByClientIdAsync(string clientId, CancellationToken cancellationToken) =>
        db.Applications.SingleOrDefaultAsync(a => a.ClientId == clientId, cancellationToken);

    public Task<bool> SlugExistsAsync(string slug, Guid? excludeId, CancellationToken cancellationToken) =>
        db.Applications.AnyAsync(a => a.Slug == slug && (!excludeId.HasValue || a.Id != excludeId.Value), cancellationToken);

    public Task<StoreConnection?> FindConnectionAsync(Guid applicationId, Guid sellerId, CancellationToken cancellationToken) =>
        db.Connections.IgnoreQueryFilters().SingleOrDefaultAsync(c => c.ApplicationId == applicationId && c.SellerId == sellerId, cancellationToken);

    public Task<StoreConnection?> GetSellerConnectionAsync(Guid connectionId, CancellationToken cancellationToken) =>
        db.Connections.SingleOrDefaultAsync(c => c.Id == connectionId, cancellationToken);

    public async Task<IReadOnlyList<StoreConnection>> ListSellerConnectionsAsync(CancellationToken cancellationToken) =>
        await db.Connections.AsNoTracking().ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<(StoreConnection Connection, PartnerApplication App)>> ListActiveConnectionsForSellerAsync(Guid sellerId, CancellationToken cancellationToken)
    {
        var connections = await db.Connections.IgnoreQueryFilters().AsNoTracking()
            .Where(c => c.SellerId == sellerId && c.Status == StoreConnectionStatus.Active)
            .ToListAsync(cancellationToken);
        if (connections.Count == 0)
        {
            return [];
        }

        var appIds = connections.Select(c => c.ApplicationId).Distinct().ToList();
        var apps = await db.Applications.AsNoTracking()
            .Where(a => appIds.Contains(a.Id) && a.Active)
            .ToDictionaryAsync(a => a.Id, cancellationToken);

        return connections
            .Where(c => apps.ContainsKey(c.ApplicationId))
            .Select(c => (c, apps[c.ApplicationId]))
            .ToList();
    }

    public Task<OAuthAuthorizationCode?> FindAuthorizationCodeByHashAsync(string codeHash, CancellationToken cancellationToken) =>
        db.AuthorizationCodes.SingleOrDefaultAsync(c => c.CodeHash == codeHash, cancellationToken);

    public Task<PartnerToken?> FindTokenByAccessHashAsync(string accessHash, CancellationToken cancellationToken) =>
        db.Tokens.IgnoreQueryFilters().SingleOrDefaultAsync(t => t.AccessTokenHash == accessHash, cancellationToken);

    public Task<PartnerToken?> FindTokenByRefreshHashAsync(string refreshHash, CancellationToken cancellationToken) =>
        db.Tokens.IgnoreQueryFilters().SingleOrDefaultAsync(t => t.RefreshTokenHash == refreshHash, cancellationToken);

    public async Task<IReadOnlyList<PartnerToken>> ListActiveTokensForConnectionAsync(Guid connectionId, CancellationToken cancellationToken) =>
        await db.Tokens.IgnoreQueryFilters()
            .Where(t => t.ConnectionId == connectionId && t.RevokedAt == null)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<WebhookDelivery>> ListSellerWebhookDeliveriesAsync(int take, CancellationToken cancellationToken) =>
        await db.WebhookDeliveries.AsNoTracking()
            .OrderByDescending(d => d.CreatedAt)
            .Take(take)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<WebhookDelivery>> ListAdminWebhookDeliveriesAsync(Guid? sellerId, Guid? applicationId, int take, CancellationToken cancellationToken)
    {
        var query = db.WebhookDeliveries.IgnoreQueryFilters().AsNoTracking();
        if (sellerId is { } sid)
        {
            query = query.Where(d => d.SellerId == sid);
        }

        if (applicationId is { } aid)
        {
            query = query.Where(d => d.ApplicationId == aid);
        }

        return await query.OrderByDescending(d => d.CreatedAt).Take(take).ToListAsync(cancellationToken);
    }

    public Task<WebhookDelivery?> GetSellerWebhookDeliveryAsync(Guid deliveryId, CancellationToken cancellationToken) =>
        db.WebhookDeliveries.SingleOrDefaultAsync(d => d.Id == deliveryId, cancellationToken);

    public async Task<IReadOnlyList<WebhookDelivery>> ListPendingWebhooksDueAsync(DateTimeOffset now, int take, CancellationToken cancellationToken) =>
        await db.WebhookDeliveries.IgnoreQueryFilters()
            .Where(d => d.Status == WebhookDeliveryStatus.Pending && d.NextAttemptAt != null && d.NextAttemptAt <= now)
            .OrderBy(d => d.NextAttemptAt)
            .Take(take)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<WebhookDelivery>> ListPendingWebhooksForConnectionAsync(Guid connectionId, CancellationToken cancellationToken) =>
        await db.WebhookDeliveries.IgnoreQueryFilters()
            .Where(d => d.ConnectionId == connectionId && d.Status == WebhookDeliveryStatus.Pending)
            .ToListAsync(cancellationToken);

    public async Task<HashSet<Guid>> FindFailedOrderWebhookIdsAsync(Guid sellerId, IReadOnlyCollection<Guid> orderIds, CancellationToken cancellationToken)
    {
        if (orderIds.Count == 0)
        {
            return [];
        }

        var ids = await db.WebhookDeliveries.IgnoreQueryFilters().AsNoTracking()
            .Where(d => d.SellerId == sellerId
                && d.EventType == "order.created"
                && d.ReferenceOrderId != null
                && orderIds.Contains(d.ReferenceOrderId.Value)
                && d.AttemptCount > 0
                && d.Status != WebhookDeliveryStatus.Delivered)
            .Select(d => d.ReferenceOrderId!.Value)
            .Distinct()
            .ToListAsync(cancellationToken);

        return ids.ToHashSet();
    }

    public void Add(PartnerApplication app) => db.Applications.Add(app);

    public void Add(StoreConnection connection) => db.Connections.Add(connection);

    public void Add(OAuthAuthorizationCode code) => db.AuthorizationCodes.Add(code);

    public void Add(PartnerToken token) => db.Tokens.Add(token);

    public void Add(WebhookDelivery delivery) => db.WebhookDeliveries.Add(delivery);

    public Task SaveChangesAsync(CancellationToken cancellationToken) => db.SaveChangesAsync(cancellationToken);
}

/// <summary>Implementação de <see cref="IPartnerIntegrationGuard"/> usada por catalog (RN-INT-01) e ordering (RN-INT-02).</summary>
internal sealed class PartnerIntegrationGuard(IPartnersStore store) : IPartnerIntegrationGuard
{
    public async Task<ActivePartnerManager?> GetActiveCatalogManagerAsync(Guid sellerId, bool forStock, CancellationToken cancellationToken)
    {
        var active = await store.ListActiveConnectionsForSellerAsync(sellerId, cancellationToken);
        foreach (var (connection, app) in active)
        {
            var manages = connection.HasScope(PartnerScopeNames.CatalogWrite)
                || (forStock && connection.HasScope(PartnerScopeNames.StockWrite));
            if (manages)
            {
                return new ActivePartnerManager(app.Id, app.Name, connection.Id);
            }
        }

        return null;
    }

    public async Task<PartnerOrderFallbackInfo> GetOrderFallbackInfoAsync(Guid sellerId, IReadOnlyCollection<Guid> orderIds, CancellationToken cancellationToken)
    {
        var active = await store.ListActiveConnectionsForSellerAsync(sellerId, cancellationToken);
        var hasOrders = active.Any(x => x.Connection.HasScope(PartnerScopeNames.OrdersWrite));
        if (!hasOrders)
        {
            return new PartnerOrderFallbackInfo(false, new HashSet<Guid>());
        }

        var failed = await store.FindFailedOrderWebhookIdsAsync(sellerId, orderIds, cancellationToken);
        return new PartnerOrderFallbackInfo(true, failed);
    }
}

/// <summary>Despacho HTTP de webhooks com assinatura HMAC-SHA256 e proteção anti-SSRF (RN-PRT-06).</summary>
internal sealed class HttpWebhookSender(HttpClient http, PartnersOptions options) : IWebhookSender
{
    public async Task<WebhookSendResult> SendAsync(
        string targetUrl,
        string eventType,
        Guid deliveryId,
        long timestampSeconds,
        string signatureHeader,
        string rawBody,
        CancellationToken cancellationToken)
    {
        var sw = Stopwatch.StartNew();
        if (!Uri.TryCreate(targetUrl, UriKind.Absolute, out var uri))
        {
            return new WebhookSendResult(false, null, 0, null, "URL de webhook inválida.");
        }

        if (!options.AllowLoopbackWebhooks)
        {
            if (uri.Scheme != Uri.UriSchemeHttps)
            {
                return new WebhookSendResult(false, null, 0, null, "HTTPS é obrigatório para webhooks em produção.");
            }

            try
            {
                var addresses = await Dns.GetHostAddressesAsync(uri.Host, cancellationToken);
                if (addresses.Length == 0 || addresses.Any(IsPrivateOrLoopback))
                {
                    return new WebhookSendResult(false, null, (int)sw.ElapsedMilliseconds, null, "Destino bloqueado pela proteção anti-SSRF.");
                }
            }
            catch (Exception ex)
            {
                return new WebhookSendResult(false, null, (int)sw.ElapsedMilliseconds, null, $"Falha DNS: {ex.Message}");
            }
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, uri)
        {
            Content = new StringContent(rawBody, Encoding.UTF8, "application/json"),
        };
        request.Headers.Add("X-Mawi-Event", eventType);
        request.Headers.Add("X-Mawi-Delivery", deliveryId.ToString());
        request.Headers.Add("X-Mawi-Timestamp", timestampSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture));
        request.Headers.Add("X-Mawi-Signature", signatureHeader);

        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(options.WebhookTimeoutSeconds, 2, 30)));
            using var response = await http.SendAsync(request, cts.Token);
            var body = await response.Content.ReadAsStringAsync(cts.Token);
            sw.Stop();
            var status = (int)response.StatusCode;
            var ok = response.IsSuccessStatusCode;
            return new WebhookSendResult(ok, status, (int)sw.ElapsedMilliseconds, body, ok ? null : $"HTTP {status}");
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            sw.Stop();
            return new WebhookSendResult(false, null, (int)sw.ElapsedMilliseconds, null, ex.Message);
        }
    }

    private static bool IsPrivateOrLoopback(IPAddress ip)
    {
        if (IPAddress.IsLoopback(ip) || ip.Equals(IPAddress.Any) || ip.Equals(IPAddress.IPv6Any))
        {
            return true;
        }

        if (ip.AddressFamily == AddressFamily.InterNetwork)
        {
            var b = ip.GetAddressBytes();
            return b[0] == 10
                || (b[0] == 172 && b[1] is >= 16 and <= 31)
                || (b[0] == 192 && b[1] == 168)
                || (b[0] == 169 && b[1] == 254)
                || b[0] == 127
                || b[0] == 0;
        }

        return ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal || ip.IsIPv6Multicast || (ip.GetAddressBytes()[0] & 0xfe) == 0xfc;
    }
}

/// <summary>Worker em segundo plano que despacha entregas de webhooks pendentes a cada 5 s.</summary>
internal sealed class WebhookDispatcherWorker(IServiceScopeFactory scopes, ILogger<WebhookDispatcherWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var dispatcher = scope.ServiceProvider.GetRequiredService<IDispatcher>();
                await dispatcher.Send(new ProcessPendingWebhooksCommand(50), stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Falha no worker de despacho de webhooks");
            }
        }
    }
}
