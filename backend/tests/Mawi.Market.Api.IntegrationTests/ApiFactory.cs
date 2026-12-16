using System.Net;
using System.Net.Http.Headers;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Mawi.Market.Api;
using Mawi.Market.Web.Auth;
using Mawi.Market.Web.Sellers;
using Testcontainers.PostgreSql;

namespace Mawi.Market.Api.IntegrationTests;

/// <summary>API real contra PostgreSQL + PostGIS em contêiner (um por execução da suíte).</summary>
public sealed class ApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    /// <summary>Cabeçalho só dos testes: simula o IP e a porta da conexão (o TestServer não tem conexão de rede).</summary>
    public const string TestPeerHeader = "X-Test-Peer";

    public const string TrustedProxy = "10.0.0.5";

    private readonly string _searchPrefix = $"test_{Guid.NewGuid():N}_";

    private readonly PostgreSqlContainer _db = new PostgreSqlBuilder()
        .WithImage("postgis/postgis:17-3.5")
        .WithDatabase("mawi_market")
        .WithUsername("mawi_market")
        .WithPassword("mawi_market_test")
        .Build();

    public async Task InitializeAsync()
    {
        await _db.StartAsync();
        await DatabaseMigrator.RunAsync(Services, ModuleCatalog.All, Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance);
    }

    public new async Task DisposeAsync()
    {
        try
        {
            using var http = new HttpClient { BaseAddress = new Uri("http://localhost:8108/"), Timeout = TimeSpan.FromSeconds(3) };
            http.DefaultRequestHeaders.Add("X-TYPESENSE-API-KEY", "mawi_market_dev");
            await http.DeleteAsync($"collections/{_searchPrefix}products");
            await http.DeleteAsync($"collections/{_searchPrefix}stores");
            await http.DeleteAsync($"collections/{_searchPrefix}listings");
        }
        catch
        {
            // Typesense opcional fora dos testes de busca
        }

        await base.DisposeAsync();
        await _db.DisposeAsync();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        // Todos os testes saem do mesmo "IP": o limite por IP (RN-IDN-02) é testado à parte.
        builder.UseSetting("Identity:MaxOtpPerIpPerHour", "100000");
        builder.UseSetting("RateLimit:PublicPerMinute", "100000");
        // Rotinas em segundo plano (Outbox, licenças) desligadas: os testes as disparam quando precisam.
        builder.UseSetting("Outbox:Enabled", "false");
        builder.UseSetting("Realtime:RedisConnectionString", "");
        builder.UseSetting("Storage:Provider", "memory");
        builder.UseSetting("PublicCache:ShortSeconds", "0");
        builder.UseSetting("PublicCache:LongSeconds", "0");
        builder.UseSetting("Search:CollectionPrefix", _searchPrefix);
        // Proxy confiável dos testes de IP real do cliente (CA-AUD-05).
        builder.UseSetting("ForwardedHeaders:KnownProxies:0", TrustedProxy);
        builder.ConfigureServices(services => services.AddTransient<IStartupFilter, TestPeerStartupFilter>());
        builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Database:ConnectionString"] = _db.GetConnectionString(),
            ["Database:MigrationsConnectionString"] = _db.GetConnectionString(),
            ["Outbox:Enabled"] = "false",
        }));
    }

    /// <summary>Cliente autenticado como um usuário membro dos vendedores informados, agindo pelo primeiro.</summary>
    public HttpClient ClientFor(Guid userId, params Guid[] sellerIds)
    {
        var client = CreateClient();
        var token = DevTokens.Issue(Services.GetRequiredService<IOptions<JwtOptions>>().Value, userId, sellerIds);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (sellerIds.Length > 0)
        {
            client.DefaultRequestHeaders.Add(SellerScopeExtensions.Header, sellerIds[0].ToString());
        }

        return client;
    }
}

/// <summary>Antes de todo o pipeline (inclusive dos cabeçalhos de proxy), aplica o "IP:porta" do cabeçalho de teste.</summary>
internal sealed class TestPeerStartupFilter : IStartupFilter
{
    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
    {
        app.Use((context, nextMiddleware) =>
        {
            if (context.Request.Headers.TryGetValue(ApiFactory.TestPeerHeader, out var peer) && IPEndPoint.TryParse(peer.ToString(), out var endpoint))
            {
                context.Connection.RemoteIpAddress = endpoint.Address;
                context.Connection.RemotePort = endpoint.Port;
            }

            return nextMiddleware(context);
        });
        next(app);
    };
}

[CollectionDefinition(Name)]
public sealed class ApiCollection : ICollectionFixture<ApiFactory>
{
    public const string Name = "api";
}
