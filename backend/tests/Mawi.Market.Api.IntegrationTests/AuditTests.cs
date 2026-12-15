using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Mawi.Market.Application.Pagination;
using Mawi.Market.Infrastructure.Outbox;
using Mawi.Market.Modules.Audit.Application;
using Mawi.Market.Modules.Audit.Contracts;
using Mawi.Market.Modules.Audit.Domain;
using Mawi.Market.Modules.Audit.Infrastructure;
using Mawi.Market.Modules.Audit.Infrastructure.Persistence;
using Mawi.Market.Modules.Identity.Application;
using Mawi.Market.Modules.Identity.Infrastructure;
using Mawi.Market.Modules.Identity.Infrastructure.Persistence;
using Mawi.Market.Modules.Sellers.Application;
using Mawi.Market.Modules.Sellers.Contracts;
using Mawi.Market.Modules.Sellers.Infrastructure;
using Mawi.Market.Modules.Sellers.Infrastructure.Persistence;
using Mawi.Market.Web.Auth;
using Mawi.Market.Web.Sellers;
using Npgsql;
using Shouldly;

namespace Mawi.Market.Api.IntegrationTests;

/// <summary>SPEC-AUD-001 — trilha de auditoria e registros de acesso.</summary>
[Collection(ApiCollection.Name)]
public sealed class AuditTests(ApiFactory api)
{
    private sealed record Session(Guid AccountId, string AccessToken, string RefreshToken);

    private static string NewPhone() => $"119{Random.Shared.Next(10_000_000, 99_999_999)}";

    private async Task<Session> Login(string phone, string app = "partner", string? peer = null)
    {
        var client = api.CreateClient();
        if (peer is not null)
        {
            client.DefaultRequestHeaders.Add(ApiFactory.TestPeerHeader, peer);
        }

        (await client.PostAsJsonAsync("/api/v1/auth/otp", new { phone })).StatusCode.ShouldBe(HttpStatusCode.Accepted);
        var code = api.Services.GetRequiredService<SimulatedOtpOutbox>().LastCodeFor(phone)!;
        var response = await client.PostAsJsonAsync("/api/v1/auth/otp/verify", new { phone, code, app, deviceId = "aparelho-teste", deviceName = "Teste", platform = "web" });
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var tokens = (await response.Content.ReadFromJsonAsync<AuthTokens>())!;
        return new Session(tokens.AccountId, tokens.AccessToken, tokens.RefreshToken);
    }

    private async Task<Session> Renew(Session session)
    {
        var response = await api.CreateClient().PostAsJsonAsync("/api/v1/auth/refresh", new { refreshToken = session.RefreshToken, app = "partner" });
        var tokens = (await response.Content.ReadFromJsonAsync<AuthTokens>())!;
        return session with { AccessToken = tokens.AccessToken, RefreshToken = tokens.RefreshToken };
    }

    private HttpClient As(Session session, Guid? sellerId = null)
    {
        var client = api.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session.AccessToken);
        if (sellerId is { } id)
        {
            client.DefaultRequestHeaders.Add(SellerScopeExtensions.Header, id.ToString());
        }

        return client;
    }

    private HttpClient Staff(Guid? userId = null, params string[] permissions)
    {
        var client = api.CreateClient();
        var token = DevTokens.Issue(api.Services.GetRequiredService<IOptions<JwtOptions>>().Value, userId ?? Guid.CreateVersion7(), [], permissions: permissions);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private Task<int> FlushAccessLogs() => api.Services.GetRequiredService<AccessLogBuffer>().FlushAsync(CancellationToken.None);

    private async Task<PagedResult<AccessLogDto>> AccessLogsOf(Guid accountId)
    {
        await FlushAccessLogs();
        var response = await Staff(null, AuditPermissions.Legal).GetAsync($"/api/v1/admin/access-logs?account={accountId}");
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return (await response.Content.ReadFromJsonAsync<PagedResult<AccessLogDto>>())!;
    }

    /// <summary>Entrega o Outbox dos módulos (a trilha chega ao schema audit por ele).</summary>
    private async Task DeliverOutbox()
    {
        var scopes = api.Services.GetRequiredService<IServiceScopeFactory>();
        while (await OutboxProcessor<SellersDbContext>.ProcessBatchAsync(scopes, NullLogger.Instance, CancellationToken.None) > 0)
        {
        }

        while (await OutboxProcessor<IdentityDbContext>.ProcessBatchAsync(scopes, NullLogger.Instance, CancellationToken.None) > 0)
        {
        }
    }

    [Fact]
    public async Task CA_AUD_01_Login_e_acesso_autenticado_ficam_registrados_com_IP_porta_e_hora()
    {
        var before = DateTimeOffset.UtcNow.AddSeconds(-1);
        var session = await Login(NewPhone(), peer: "198.51.100.10:40001");
        var me = As(session);
        me.DefaultRequestHeaders.Add(ApiFactory.TestPeerHeader, "198.51.100.11:40002");
        (await me.GetAsync("/api/v1/me")).StatusCode.ShouldBe(HttpStatusCode.OK);

        var logs = (await AccessLogsOf(session.AccountId)).Items;

        var login = logs.Single(l => l.Action == "login partner");
        login.IpAddress.ShouldBe("198.51.100.10");
        login.Port.ShouldBe(40001);
        login.DeviceId.ShouldBe("aparelho-teste");
        login.OccurredAt.ShouldBeGreaterThan(before);

        var access = logs.Single(l => l.Action == "GET /api/v1/me");
        access.IpAddress.ShouldBe("198.51.100.11");
        access.Port.ShouldBe(40002);
        access.DeviceId.ShouldBe("aparelho-teste");
    }

    [Fact]
    public async Task CA_AUD_02_Rotina_apaga_registros_com_mais_de_6_meses_e_mantem_os_novos()
    {
        var now = DateTimeOffset.UtcNow;
        var cutoff = AccessLog.RetentionCutoff(now);
        var account = Guid.CreateVersion7();
        var sevenMonths = now.AddMonths(-7);

        await using (var scope = api.Services.CreateAsyncScope())
        {
            // Partição mensal antiga (derrubada inteira) + linhas na partição padrão (apagadas uma a uma).
            await scope.ServiceProvider.GetRequiredService<AccessLogRetention>().EnsurePartitionsAsync(sevenMonths, sevenMonths, CancellationToken.None);
            var db = scope.ServiceProvider.GetRequiredService<AuditDbContext>();
            db.AccessLogs.AddRange(
                AccessLog.Create(account, sevenMonths, "203.0.113.1", 1000, null, null, "antigo"),
                AccessLog.Create(account, cutoff.AddDays(-1), "203.0.113.2", 1001, null, null, "na borda"),
                AccessLog.Create(account, now.AddMonths(-5), "203.0.113.3", 1002, null, null, "recente"),
                AccessLog.Create(account, now.AddMinutes(-1), "203.0.113.4", 1003, null, null, "agora"));
            await db.SaveChangesAsync();
        }

        await using (var scope = api.Services.CreateAsyncScope())
        {
            var dropped = await scope.ServiceProvider.GetRequiredService<AccessLogRetention>().ExpireAsync(now, CancellationToken.None);
            dropped.ShouldBeGreaterThanOrEqualTo(1);
        }

        var remaining = (await AccessLogsOf(account)).Items.Select(l => l.Action).ToList();
        remaining.ShouldBe(["agora", "recente"], ignoreOrder: true);

        await using var check = api.Services.CreateAsyncScope();
        var partitions = await check.ServiceProvider.GetRequiredService<AuditDbContext>().Database
            .SqlQueryRaw<string>("SELECT relname AS \"Value\" FROM pg_class WHERE relname = {0}", AccessLogRetention.PartitionName(sevenMonths))
            .ToListAsync();
        partitions.ShouldBeEmpty();
    }

    [Fact]
    public async Task RN_AUD_03_Ninguem_altera_nem_apaga_registros()
    {
        var account = Guid.CreateVersion7();
        await using var scope = api.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AuditDbContext>();
        db.AccessLogs.Add(AccessLog.Create(account, DateTimeOffset.UtcNow, "203.0.113.9", 1, null, null, "teste"));
        db.AuditEntries.Add(AuditEntry.Create(Guid.CreateVersion7(), null, account, "account", account, "teste", null, null, DateTimeOffset.UtcNow));
        await db.SaveChangesAsync();

        foreach (var sql in new[]
                 {
                     "UPDATE audit.access_logs SET ip_address = '0.0.0.0' WHERE account_id = {0}",
                     "DELETE FROM audit.access_logs WHERE account_id = {0}",
                     "UPDATE audit.audit_entries SET action = 'x' WHERE entity_id = {0}",
                     "DELETE FROM audit.audit_entries WHERE entity_id = {0}",
                 })
        {
            var error = await Should.ThrowAsync<PostgresException>(() => db.Database.ExecuteSqlRawAsync(sql, account));
            error.MessageText.ShouldContain("imutáveis");
        }
    }

    [Fact]
    public async Task CA_AUD_03_Sem_audit_legal_a_consulta_de_registros_de_acesso_da_403_e_a_consulta_legal_fica_na_trilha()
    {
        var account = Guid.CreateVersion7();
        (await Staff(null, AuditPermissions.Read, SellersPermissions.Review).GetAsync($"/api/v1/admin/access-logs?account={account}"))
            .StatusCode.ShouldBe(HttpStatusCode.Forbidden);

        var lawyer = Guid.CreateVersion7();
        (await Staff(lawyer, AuditPermissions.Legal).GetAsync($"/api/v1/admin/access-logs?account={account}")).StatusCode.ShouldBe(HttpStatusCode.OK);

        var trail = await Staff(null, AuditPermissions.Read).GetFromJsonAsync<PagedResult<AuditEntryDto>>($"/api/v1/admin/audit?entityId={account}");
        var searched = trail!.Items.ShouldHaveSingleItem();
        searched.Action.ShouldBe("access_logs.searched");
        searched.ActorId.ShouldBe(lawyer);

        // Busca pelo telefone também funciona; telefone sem conta → 404.
        (await Staff(null, AuditPermissions.Legal).GetAsync($"/api/v1/admin/access-logs?account={NewPhone()}")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task CA_AUD_04_Dono_ve_quem_alterou_a_loja_quando_e_o_valor_anterior()
    {
        // Equivalente ao "preço do item" da spec até existir o catálogo (CAT-001): o gerente muda o nome da loja.
        var owner = await Login(NewPhone());
        var created = await As(owner).PostAsJsonAsync("/api/v1/me/sellers", new { cnpj = SimulatedCnpjLookup.Make($"{Random.Shared.Next(30_000_000, 99_999_999)}0001") });
        var seller = (await created.Content.ReadFromJsonAsync<MySellerDto>())!;
        owner = await Renew(owner);
        var ownerClient = As(owner, seller.Id);

        var managerPhone = NewPhone();
        (await ownerClient.PostAsJsonAsync("/api/v1/seller/invitations", new { phone = managerPhone, role = "manager" })).StatusCode.ShouldBe(HttpStatusCode.Created);
        var manager = await Login(managerPhone);
        var invitation = (await As(manager).GetFromJsonAsync<List<MyInvitationDto>>("/api/v1/me/invitations"))!.Single(i => i.SellerId == seller.Id);
        (await As(manager).PostAsync($"/api/v1/me/invitations/{invitation.Id}/accept", null)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        manager = await Renew(manager);
        var managerClient = As(manager, seller.Id);

        var before = DateTimeOffset.UtcNow.AddSeconds(-1);
        (await managerClient.PatchAsJsonAsync("/api/v1/seller/profile", new { tradeName = "Nome Novo da Loja" })).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await ownerClient.PutAsJsonAsync("/api/v1/seller/payout", new { pixKey = "dono@exemplo.com.br" })).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        await DeliverOutbox();

        var trail = (await ownerClient.GetFromJsonAsync<PagedResult<AuditEntryDto>>("/api/v1/seller/audit"))!.Items;
        var renamed = trail.Single(e => e.Action == "seller.profile_updated");
        renamed.ActorId.ShouldBe(manager.AccountId);
        renamed.ActorName.ShouldNotBeNullOrEmpty();
        renamed.OccurredAt.ShouldBeGreaterThan(before);
        renamed.Before!["tradeName"].ShouldStartWith("Empresa Simulada");
        renamed.After!["tradeName"].ShouldBe("Nome Novo da Loja");
        renamed.After.Keys.ShouldBe(["tradeName"]);

        // Dado sensível mascarado (RN-AUD-02).
        var payout = trail.Single(e => e.Action == "seller.payout_changed");
        payout.After!["pixKey"].ShouldBe("••••m.br");
        var lastDigits = managerPhone[^4..];
        trail.ShouldContain(e => e.Action == "member.invited" && e.After!["phone"]!.EndsWith(lastDigits, StringComparison.Ordinal));
        trail.ShouldContain(e => e.Action == "member.joined" && e.ActorId == manager.AccountId);
        trail.ShouldContain(e => e.Action == "seller.created" && e.ActorId == owner.AccountId);

        // RN-AUD-05: o gerente não vê a trilha; o operador com audit.read vê a mesma.
        (await managerClient.GetAsync("/api/v1/seller/audit")).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        var operatorView = await Staff(null, AuditPermissions.Read).GetFromJsonAsync<PagedResult<AuditEntryDto>>($"/api/v1/admin/audit?sellerId={seller.Id}");
        operatorView!.Items.Select(e => e.Id).ShouldBe(trail.Select(e => e.Id));
    }

    [Fact]
    public async Task CA_AUD_05_Atras_do_proxy_confiavel_vale_o_IP_e_a_porta_do_cliente()
    {
        var account = Guid.CreateVersion7();
        var viaProxy = Staff(account);
        viaProxy.DefaultRequestHeaders.Add(ApiFactory.TestPeerHeader, $"{ApiFactory.TrustedProxy}:5555");
        viaProxy.DefaultRequestHeaders.Add("X-Forwarded-For", "203.0.113.7:51234");
        await viaProxy.GetAsync("/api/v1/me/sellers");

        // Quem não é o proxy confiável não consegue forjar o IP pelo cabeçalho.
        var forged = Staff(account);
        forged.DefaultRequestHeaders.Add(ApiFactory.TestPeerHeader, "198.51.100.20:1234");
        forged.DefaultRequestHeaders.Add("X-Forwarded-For", "203.0.113.99:9999");
        await forged.GetAsync("/api/v1/me/invitations");

        var logs = (await AccessLogsOf(account)).Items;
        var proxied = logs.Single(l => l.Action == "GET /api/v1/me/sellers");
        proxied.IpAddress.ShouldBe("203.0.113.7");
        proxied.Port.ShouldBe(51234);
        var direct = logs.Single(l => l.Action == "GET /api/v1/me/invitations");
        direct.IpAddress.ShouldBe("198.51.100.20");
        direct.Port.ShouldBe(1234);
    }
}
