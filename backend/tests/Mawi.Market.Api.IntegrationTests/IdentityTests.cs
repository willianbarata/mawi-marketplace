using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Mawi.Market.Modules.Identity.Application;
using Mawi.Market.Modules.Identity.Contracts;
using Mawi.Market.Modules.Identity.Infrastructure;
using Mawi.Market.Modules.Identity.Infrastructure.Persistence;
using Mawi.Market.Web.Auth;
using Shouldly;

namespace Mawi.Market.Api.IntegrationTests;

/// <summary>SPEC-IDN-001 — login por telefone, conta única e sessões.</summary>
[Collection(ApiCollection.Name)]
public sealed class IdentityTests(ApiFactory api)
{
    private sealed record Problem(string Code);

    private static string NewPhone() => $"119{Random.Shared.Next(10_000_000, 99_999_999)}";

    private async Task<HttpResponseMessage> RequestOtp(HttpClient client, string phone) =>
        await client.PostAsJsonAsync("/api/v1/auth/otp", new { phone });

    private string LastCode(string phone) => api.Services.GetRequiredService<SimulatedOtpOutbox>().LastCodeFor(phone)!;

    private async Task<HttpResponseMessage> Verify(HttpClient client, string phone, string code, string app = "consumer", string device = "device-a") =>
        await client.PostAsJsonAsync("/api/v1/auth/otp/verify", new { phone, code, app, deviceId = device, deviceName = "Teste", platform = "android" });

    private async Task<AuthTokens> Login(string phone, string app = "consumer", string device = "device-a")
    {
        var client = api.CreateClient();
        (await RequestOtp(client, phone)).StatusCode.ShouldBe(HttpStatusCode.Accepted);
        var response = await Verify(client, phone, LastCode(phone), app, device);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return (await response.Content.ReadFromJsonAsync<AuthTokens>())!;
    }

    private HttpClient Authorized(string accessToken)
    {
        var client = api.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return client;
    }

    private async Task<HttpResponseMessage> Refresh(string refreshToken, string app = "consumer") =>
        await api.CreateClient().PostAsJsonAsync("/api/v1/auth/refresh", new { refreshToken, app });

    private static async Task<string> CodeOf(HttpResponseMessage response) => (await response.Content.ReadFromJsonAsync<Problem>())!.Code;

    private async Task<List<string>> OutboxTypes()
    {
        await using var scope = api.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        return await db.OutboxMessages.Select(m => m.Type).ToListAsync();
    }

    [Fact]
    public async Task CA_IDN_01_Telefone_novo_cria_conta_de_consumidor_com_sessao_ativa()
    {
        var tokens = await Login(NewPhone());
        tokens.IsNewAccount.ShouldBeTrue();

        var client = Authorized(tokens.AccessToken);
        var me = await client.GetFromJsonAsync<MeDto>("/api/v1/me");
        me!.Id.ShouldBe(tokens.AccountId);
        var sessions = await client.GetFromJsonAsync<List<SessionDto>>("/api/v1/me/sessions");
        sessions.ShouldHaveSingleItem().Current.ShouldBeTrue();
    }

    [Fact]
    public async Task CA_IDN_02_Cinco_codigos_errados_bloqueiam_e_avisam_o_antifraude()
    {
        var phone = NewPhone();
        var client = api.CreateClient();
        await RequestOtp(client, phone);
        var wrong = LastCode(phone) == "000000" ? "111111" : "000000";

        for (var i = 1; i <= 4; i++)
        {
            (await CodeOf(await Verify(client, phone, wrong))).ShouldBe("identity.otp_invalid");
        }

        var fifth = await Verify(client, phone, wrong);
        fifth.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
        (await CodeOf(fifth)).ShouldBe("identity.otp_locked");

        var sixth = await Verify(client, phone, LastCode(phone));
        sixth.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
        (await RequestOtp(client, phone)).StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
        (await OutboxTypes()).ShouldContain(t => t.Contains(nameof(OtpLockedOutIntegrationEvent)));
    }

    [Fact]
    public async Task CA_IDN_03_Telefone_ja_cadastrado_entra_na_mesma_conta()
    {
        var phone = NewPhone();
        var first = await Login(phone);
        var second = await Login(phone, device: "device-b");

        second.AccountId.ShouldBe(first.AccountId);
        second.IsNewAccount.ShouldBeFalse();
    }

    [Fact]
    public async Task CA_IDN_04_Sexto_pedido_de_codigo_na_hora_e_recusado_com_tempo_de_espera()
    {
        var phone = NewPhone();
        var client = api.CreateClient();
        for (var i = 0; i < 5; i++)
        {
            (await RequestOtp(client, phone)).StatusCode.ShouldBe(HttpStatusCode.Accepted);
        }

        var sixth = await RequestOtp(client, phone);
        sixth.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
        var body = await sixth.Content.ReadAsStringAsync();
        body.ShouldContain("identity.otp_rate_limited");
        body.ShouldContain("min");
    }

    [Fact]
    public async Task CA_IDN_05_Encerrar_uma_sessao_nao_derruba_a_outra()
    {
        var phone = NewPhone();
        var a = await Login(phone, device: "celular");
        var b = await Login(phone, device: "tablet");

        var client = Authorized(b.AccessToken);
        var sessions = await client.GetFromJsonAsync<List<SessionDto>>("/api/v1/me/sessions");
        sessions!.Count.ShouldBe(2);
        var other = sessions.Single(s => !s.Current);
        (await client.DeleteAsync($"/api/v1/me/sessions/{other.Id}")).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        (await Refresh(a.RefreshToken)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await Refresh(b.RefreshToken)).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task CA_IDN_06_Sessao_do_app_consumidor_nao_vale_no_MAWI_Parceiro()
    {
        var phone = NewPhone();
        var consumer = await Login(phone, app: ClientApps.Consumer);

        (await Refresh(consumer.RefreshToken, ClientApps.Partner)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);

        var partner = await Login(phone, app: ClientApps.Partner, device: "celular-da-loja");
        partner.AccountId.ShouldBe(consumer.AccountId);
        (await Refresh(partner.RefreshToken, ClientApps.Partner)).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task CA_IDN_07_CPF_de_outra_conta_e_recusado_e_vai_para_verificacao()
    {
        const string cpf = "390.533.447-05";
        var owner = Authorized((await Login(NewPhone())).AccessToken);
        var intruder = Authorized((await Login(NewPhone())).AccessToken);

        (await owner.PutAsJsonAsync("/api/v1/me/cpf", new { cpf })).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        var response = await intruder.PutAsJsonAsync("/api/v1/me/cpf", new { cpf = "39053344705" });
        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await CodeOf(response)).ShouldBe("identity.cpf_in_use");
        (await OutboxTypes()).ShouldContain(t => t.Contains(nameof(CpfConflictIntegrationEvent)));
    }

    [Fact]
    public async Task CA_IDN_08_Exclusao_anonimiza_e_encerra_as_sessoes()
    {
        var phone = NewPhone();
        var tokens = await Login(phone);
        var client = Authorized(tokens.AccessToken);
        (await client.PatchAsJsonAsync("/api/v1/me", new { name = "Ana", email = "ana@exemplo.com" })).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        (await client.PostAsync("/api/v1/me/deletion", null)).StatusCode.ShouldBe(HttpStatusCode.Accepted);

        (await client.GetAsync("/api/v1/me")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await Refresh(tokens.RefreshToken)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);

        await using (var scope = api.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
            var account = await db.Accounts.SingleAsync(a => a.Id == new Mawi.Market.Modules.Identity.Domain.AccountId(tokens.AccountId));
            account.Phone.ShouldBeNull();
            account.Name.ShouldBeNull();
            account.Email.ShouldBeNull();
        }

        var again = await Login(phone);
        again.IsNewAccount.ShouldBeTrue();
        again.AccountId.ShouldNotBe(tokens.AccountId);
    }

    [Fact]
    public async Task RN_IDN_05_Token_de_renovacao_reusado_revoga_a_sessao()
    {
        var tokens = await Login(NewPhone());
        var renewed = (await (await Refresh(tokens.RefreshToken)).Content.ReadFromJsonAsync<AuthTokens>())!;

        (await Refresh(tokens.RefreshToken)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await Refresh(renewed.RefreshToken)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task RN_IDN_07_Conta_bloqueada_nao_recebe_codigo_nem_renova()
    {
        var phone = NewPhone();
        var tokens = await Login(phone);
        var jwt = api.Services.GetRequiredService<IOptions<JwtOptions>>().Value;
        var operatorClient = Authorized(DevTokens.Issue(jwt, Guid.CreateVersion7(), [], permissions: [IdentityPermissions.Block]));
        var someone = Authorized(DevTokens.Issue(jwt, Guid.CreateVersion7(), []));

        (await someone.PostAsJsonAsync($"/api/v1/admin/accounts/{tokens.AccountId}/block", new { reason = "fraude" })).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await operatorClient.PostAsJsonAsync($"/api/v1/admin/accounts/{tokens.AccountId}/block", new { reason = "fraude" })).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        var otp = await RequestOtp(api.CreateClient(), phone);
        otp.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await CodeOf(otp)).ShouldBe("identity.login_unavailable");
        var refresh = await Refresh(tokens.RefreshToken);
        refresh.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await CodeOf(refresh)).ShouldBe("identity.login_unavailable");
    }

    [Fact]
    public async Task Telefone_fixo_ou_invalido_e_recusado()
    {
        var response = await RequestOtp(api.CreateClient(), "(11) 3333-4444");
        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await CodeOf(response)).ShouldBe("identity.phone_invalid");
    }
}
