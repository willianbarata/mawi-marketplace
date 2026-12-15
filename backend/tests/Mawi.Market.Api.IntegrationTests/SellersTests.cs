using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Mawi.Market.Application.Messaging;
using Mawi.Market.Modules.Catalog.Application;
using Mawi.Market.Modules.Identity.Application;
using Mawi.Market.Modules.Identity.Infrastructure;
using Mawi.Market.Modules.Sellers.Application;
using Mawi.Market.Modules.Sellers.Contracts;
using Mawi.Market.Modules.Sellers.Domain;
using Mawi.Market.Modules.Sellers.Infrastructure;
using Mawi.Market.Modules.Sellers.Infrastructure.Persistence;
using Mawi.Market.SharedKernel.Time;
using Mawi.Market.Web.Auth;
using Mawi.Market.Web.Sellers;
using Shouldly;

namespace Mawi.Market.Api.IntegrationTests;

/// <summary>SPEC-SEL-001 — cadastro, verificação e equipe da loja.</summary>
[Collection(ApiCollection.Name)]
public sealed class SellersTests(ApiFactory api)
{
    private sealed record Problem(string Code);

    private sealed record Session(Guid AccountId, string AccessToken, string RefreshToken, string Phone);

    private static string NewPhone() => $"119{Random.Shared.Next(10_000_000, 99_999_999)}";

    private static string NewCnpj(string? root = null) =>
        SimulatedCnpjLookup.Make($"{root ?? Random.Shared.Next(30_000_000, 99_999_999).ToString(System.Globalization.CultureInfo.InvariantCulture)}0001");

    private static async Task<string> CodeOf(HttpResponseMessage response) => (await response.Content.ReadFromJsonAsync<Problem>())!.Code;

    private async Task<Session> Login(string? phone = null)
    {
        phone ??= NewPhone();
        var client = api.CreateClient();
        (await client.PostAsJsonAsync("/api/v1/auth/otp", new { phone })).StatusCode.ShouldBe(HttpStatusCode.Accepted);
        var code = api.Services.GetRequiredService<SimulatedOtpOutbox>().LastCodeFor(phone)!;
        var response = await client.PostAsJsonAsync("/api/v1/auth/otp/verify", new { phone, code, app = "partner", deviceId = "portal", deviceName = "Teste", platform = "web" });
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var tokens = (await response.Content.ReadFromJsonAsync<AuthTokens>())!;
        return new Session(tokens.AccountId, tokens.AccessToken, tokens.RefreshToken, phone);
    }

    /// <summary>Renova a sessão: o token novo traz as lojas de que a conta é membro agora.</summary>
    private async Task<Session> Renew(Session session)
    {
        var response = await api.CreateClient().PostAsJsonAsync("/api/v1/auth/refresh", new { refreshToken = session.RefreshToken, app = "partner" });
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var tokens = (await response.Content.ReadFromJsonAsync<AuthTokens>())!;
        return session with { AccessToken = tokens.AccessToken, RefreshToken = tokens.RefreshToken };
    }

    private static IEnumerable<Guid> SellerClaims(string accessToken) =>
        new JwtSecurityTokenHandler().ReadJwtToken(accessToken).Claims.Where(c => c.Type == MawiClaims.Seller).Select(c => Guid.Parse(c.Value));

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

    private HttpClient Operator()
    {
        var client = api.CreateClient();
        var token = DevTokens.Issue(api.Services.GetRequiredService<IOptions<JwtOptions>>().Value, Guid.CreateVersion7(), [], permissions: [SellersPermissions.Review]);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private static object Address(string city = "Cidade Exemplo") =>
        new { zipCode = "01001-000", street = "Praça da Sé", number = "100", district = "Centro", city, state = "SP" };

    /// <summary>Dono entra, cadastra a loja, renova o token e completa endereço e telefone.</summary>
    private async Task<(Session Owner, Guid SellerId, HttpClient Client)> NewStore()
    {
        var owner = await Login();
        var created = await As(owner).PostAsJsonAsync("/api/v1/me/sellers", new { cnpj = NewCnpj() });
        created.StatusCode.ShouldBe(HttpStatusCode.Created);
        var seller = (await created.Content.ReadFromJsonAsync<MySellerDto>())!;
        owner = await Renew(owner);
        var client = As(owner, seller.Id);
        (await client.PatchAsJsonAsync("/api/v1/seller/profile", new { publicPhone = "(11) 3333-4444", address = Address() })).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        return (owner, seller.Id, client);
    }

    private async Task<Session> AddMember(HttpClient ownerClient, Guid sellerId, string role)
    {
        var phone = NewPhone();
        (await ownerClient.PostAsJsonAsync("/api/v1/seller/invitations", new { phone, role })).StatusCode.ShouldBe(HttpStatusCode.Created);
        var member = await Login(phone);
        var invitations = await As(member).GetFromJsonAsync<List<MyInvitationDto>>("/api/v1/me/invitations");
        var invitation = invitations!.Single(i => i.SellerId == sellerId);
        (await As(member).PostAsync($"/api/v1/me/invitations/{invitation.Id}/accept", null)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        return await Renew(member);
    }

    [Fact]
    public async Task CA_SEL_03_CNPJ_baixado_nao_cadastra()
    {
        var owner = await Login();
        var response = await As(owner).PostAsJsonAsync("/api/v1/me/sellers", new { cnpj = NewCnpj(SimulatedCnpjLookup.InactiveRoot) });
        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await CodeOf(response)).ShouldBe("sellers.cnpj_inactive");

        var unknown = await As(owner).PostAsJsonAsync("/api/v1/me/sellers", new { cnpj = NewCnpj(SimulatedCnpjLookup.UnknownRoot) });
        (await CodeOf(unknown)).ShouldBe("sellers.cnpj_not_found");
        (await CodeOf(await As(owner).PostAsJsonAsync("/api/v1/me/sellers", new { cnpj = "11.111.111/1111-11" }))).ShouldBe("cnpj.invalid");
    }

    [Fact]
    public async Task CNPJ_ja_cadastrado_vira_conflito()
    {
        var cnpj = NewCnpj();
        (await As(await Login()).PostAsJsonAsync("/api/v1/me/sellers", new { cnpj })).StatusCode.ShouldBe(HttpStatusCode.Created);
        var again = await As(await Login()).PostAsJsonAsync("/api/v1/me/sellers", new { cnpj });
        again.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await CodeOf(again)).ShouldBe("sellers.cnpj_in_use");
    }

    [Fact]
    public async Task RN_SEL_06_Token_do_parceiro_traz_as_lojas_da_tabela_de_membros()
    {
        var owner = await Login();
        SellerClaims(owner.AccessToken).ShouldBeEmpty();
        var created = await As(owner).PostAsJsonAsync("/api/v1/me/sellers", new { cnpj = NewCnpj() });
        var seller = (await created.Content.ReadFromJsonAsync<MySellerDto>())!;
        seller.Role.ShouldBe("owner");
        seller.Status.ShouldBe("draft");

        // Token antigo ainda não tem a loja; depois de renovar, tem.
        (await As(owner, seller.Id).GetAsync("/api/v1/seller/profile")).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        owner = await Renew(owner);
        SellerClaims(owner.AccessToken).ShouldBe([seller.Id]);
        var profile = await As(owner, seller.Id).GetFromJsonAsync<SellerProfileDto>("/api/v1/seller/profile");
        profile!.MyRole.ShouldBe("owner");
        (await As(owner).GetFromJsonAsync<List<MySellerDto>>("/api/v1/me/sellers"))!.ShouldHaveSingleItem().Id.ShouldBe(seller.Id);
    }

    [Fact]
    public async Task CA_SEL_04_Loja_em_analise_nao_aparece_e_aprovada_aparece()
    {
        var (_, sellerId, client) = await NewStore();
        (await client.PostAsync("/api/v1/seller/submit", null)).StatusCode.ShouldBe(HttpStatusCode.Accepted);
        var slug = (await client.GetFromJsonAsync<SellerProfileDto>("/api/v1/seller/profile"))!.Slug;

        var anonymous = api.CreateClient();
        (await anonymous.GetAsync($"/api/v1/public/sellers/{slug}")).StatusCode.ShouldBe(HttpStatusCode.NotFound);

        var op = Operator();
        (await op.GetFromJsonAsync<List<SellerReviewItemDto>>("/api/v1/admin/sellers"))!.ShouldContain(s => s.Id == sellerId && s.Status == "in_review");
        (await op.PostAsJsonAsync($"/api/v1/admin/sellers/{sellerId}/approve", new { })).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        // RN-SEL-08: só aparece com a cidade cadastrada e aberta (a pré-lançamento está em RN_SEL_08_...).
        await TestCities.ExampleCityOpen(api);
        var shown = await anonymous.GetFromJsonAsync<PublicSellerDto>($"/api/v1/public/sellers/{slug}");
        shown!.City.ShouldBe("Cidade Exemplo");
        var detail = await op.GetFromJsonAsync<SellerReviewDetailDto>($"/api/v1/admin/sellers/{sellerId}");
        detail!.Decisions.ShouldHaveSingleItem().Decision.ShouldBe("approved");
    }

    [Fact]
    public async Task RN_SEL_08_Loja_aprovada_em_cidade_em_pre_lancamento_nao_aparece()
    {
        await TestCities.Ensure(api, "Cidade Futura", "SP", "3599998", -21.00, -48.00, radiusKm: 10, open: false);
        var (_, sellerId, client) = await NewStore();
        (await client.PatchAsJsonAsync("/api/v1/seller/profile", new { address = Address("Cidade Futura") })).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await client.PostAsync("/api/v1/seller/submit", null)).StatusCode.ShouldBe(HttpStatusCode.Accepted);
        (await Operator().PostAsJsonAsync($"/api/v1/admin/sellers/{sellerId}/approve", new { })).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        var slug = (await client.GetFromJsonAsync<SellerProfileDto>("/api/v1/seller/profile"))!.Slug;

        (await api.CreateClient().GetAsync($"/api/v1/public/sellers/{slug}")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task RN_SEL_04_Ajuste_pedido_volta_para_o_dono_com_o_motivo()
    {
        var (_, sellerId, client) = await NewStore();
        await client.PostAsync("/api/v1/seller/submit", null);
        var op = Operator();
        var noReason = await op.PostAsJsonAsync($"/api/v1/admin/sellers/{sellerId}/request-changes", new { reason = "" });
        (await CodeOf(noReason)).ShouldBe("sellers.reason_required");
        (await op.PostAsJsonAsync($"/api/v1/admin/sellers/{sellerId}/request-changes", new { reason = "Telefone não atende" })).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        var profile = await client.GetFromJsonAsync<SellerProfileDto>("/api/v1/seller/profile");
        profile!.Status.ShouldBe("changes_requested");
        profile.ReviewNote.ShouldBe("Telefone não atende");
        (await client.PostAsync("/api/v1/seller/submit", null)).StatusCode.ShouldBe(HttpStatusCode.Accepted);
    }

    [Fact]
    public async Task Revisao_exige_permissao_de_operador()
    {
        var (owner, sellerId, _) = await NewStore();
        (await As(owner).GetAsync("/api/v1/admin/sellers")).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await As(owner).PostAsJsonAsync($"/api/v1/admin/sellers/{sellerId}/approve", new { })).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task CA_SEL_05_Atendente_nao_altera_dados_de_recebimento()
    {
        var (_, sellerId, ownerClient) = await NewStore();
        var attendant = await AddMember(ownerClient, sellerId, "attendant");

        var response = await As(attendant, sellerId).PutAsJsonAsync("/api/v1/seller/payout", new { pixKey = "golpe@pix.com" });
        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await CodeOf(response)).ShouldBe("sellers.role_forbidden");
        (await ownerClient.PutAsJsonAsync("/api/v1/seller/payout", new { pixKey = "loja@pix.com" })).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await ownerClient.GetFromJsonAsync<SellerProfileDto>("/api/v1/seller/profile"))!.HasPayout.ShouldBeTrue();
    }

    [Fact]
    public async Task CA_SEL_06_Convite_aceito_vira_membro_com_o_papel()
    {
        var (_, sellerId, ownerClient) = await NewStore();
        var cook = await AddMember(ownerClient, sellerId, "kitchen");

        SellerClaims(cook.AccessToken).ShouldContain(sellerId);
        (await As(cook, sellerId).GetFromJsonAsync<SellerProfileDto>("/api/v1/seller/profile"))!.MyRole.ShouldBe("kitchen");
        var members = (await ownerClient.GetFromJsonAsync<List<MemberDto>>("/api/v1/seller/members"))!;
        members.Single(m => m.AccountId == cook.AccountId).Role.ShouldBe("kitchen");
        members.Single(m => m.AccountId == cook.AccountId).MaskedPhone.ShouldEndWith(cook.Phone[^4..]);
        (await ownerClient.GetFromJsonAsync<List<InvitationDto>>("/api/v1/seller/invitations"))!.ShouldBeEmpty();

        // Cozinha não vê a equipe; removido, perde o acesso na hora (papel lido do banco).
        (await As(cook, sellerId).GetAsync("/api/v1/seller/members")).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await ownerClient.DeleteAsync($"/api/v1/seller/members/{cook.AccountId}")).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await As(cook, sellerId).GetAsync("/api/v1/seller/profile")).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Convite_de_outro_telefone_nao_pode_ser_aceito()
    {
        var (_, sellerId, ownerClient) = await NewStore();
        var invited = await ownerClient.PostAsJsonAsync("/api/v1/seller/invitations", new { phone = NewPhone(), role = "attendant" });
        var invitation = (await invited.Content.ReadFromJsonAsync<InvitationDto>())!;
        var stranger = await Login();
        (await As(stranger).GetFromJsonAsync<List<MyInvitationDto>>("/api/v1/me/invitations"))!.ShouldBeEmpty();
        (await As(stranger).PostAsync($"/api/v1/me/invitations/{invitation.Id}/accept", null)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        SellerClaims((await Renew(stranger)).AccessToken).ShouldNotContain(sellerId);
    }

    [Fact]
    public async Task CA_SEL_07_e_CA_SEL_01_Categoria_regulada_so_com_licenca_aprovada()
    {
        var (_, sellerId, client) = await NewStore();
        var added = await client.PostAsJsonAsync("/api/v1/seller/licenses", new { type = LicenseTypes.AnpGlpReseller, number = "ANP-0001", validUntil = DateOnly.FromDateTime(DateTime.UtcNow.AddYears(1)) });
        added.StatusCode.ShouldBe(HttpStatusCode.Created);
        var license = (await added.Content.ReadFromJsonAsync<LicenseDto>())!;
        license.Status.ShouldBe("in_review");

        // O catálogo (SPEC-CAT-001) pergunta isso antes de publicar item de categoria regulada.
        (await HasLicense(sellerId, LicenseTypes.AnpGlpReseller)).ShouldBeFalse();
        (await HasLicense(sellerId, LicenseTypes.Afe)).ShouldBeFalse();

        (await Operator().PostAsync($"/api/v1/admin/sellers/{sellerId}/licenses/{license.Id}/approve", null)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await HasLicense(sellerId, LicenseTypes.AnpGlpReseller)).ShouldBeTrue();
        (await HasLicense(sellerId, LicenseTypes.Afe)).ShouldBeFalse();
        (await client.GetFromJsonAsync<List<LicenseDto>>("/api/v1/seller/licenses"))!.ShouldHaveSingleItem().Status.ShouldBe("valid");
    }

    [Fact]
    public async Task CA_SEL_02_e_CA_SEL_08_Rotina_diaria_suspende_no_vencimento_e_avisa_30_dias_antes()
    {
        var (owner, sellerId, client) = await NewStore();
        var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(-3));
        var expiring = await AddApprovedLicense(client, sellerId, LicenseTypes.SanitaryLicense, today.AddDays(30));
        var dueTomorrow = await AddApprovedLicense(client, sellerId, LicenseTypes.AnpGlpReseller, today.AddDays(1));

        await RunDailyJob(DateTimeOffset.UtcNow);
        await RunDailyJob(DateTimeOffset.UtcNow); // segunda vez no mesmo dia: aviso não repete
        await RunDailyJob(DateTimeOffset.UtcNow.AddDays(1)); // amanhã a ANP vence

        var licenses = (await client.GetFromJsonAsync<List<LicenseDto>>("/api/v1/seller/licenses"))!;
        licenses.Single(l => l.Id == dueTomorrow).Status.ShouldBe("expired");
        licenses.Single(l => l.Id == expiring).Status.ShouldBe("valid");
        (await HasLicense(sellerId, LicenseTypes.AnpGlpReseller)).ShouldBeFalse();

        var events = await OutboxFor(sellerId);
        events.Count(e => e.Type.Contains(nameof(LicenseExpiringIntegrationEvent))).ShouldBe(2); // as duas estavam a ≤ 30 dias, uma vez cada
        events.ShouldContain(e => e.Type.Contains(nameof(LicenseExpiredIntegrationEvent)) && e.Payload.Contains(owner.AccountId.ToString()));
    }

    private async Task<Guid> AddApprovedLicense(HttpClient client, Guid sellerId, string type, DateOnly validUntil)
    {
        var added = await client.PostAsJsonAsync("/api/v1/seller/licenses", new { type, number = $"N-{Random.Shared.Next()}", validUntil });
        added.StatusCode.ShouldBe(HttpStatusCode.Created);
        var license = (await added.Content.ReadFromJsonAsync<LicenseDto>())!;
        (await Operator().PostAsync($"/api/v1/admin/sellers/{sellerId}/licenses/{license.Id}/approve", null)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        return license.Id;
    }

    private async Task<bool> HasLicense(Guid sellerId, string type)
    {
        await using var scope = api.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ISellerDirectory>().HasValidLicenseAsync(sellerId, type, CancellationToken.None);
    }

    /// <summary>Roda a rotina diária com o relógio no dia informado (host derivado, mesmo banco).</summary>
    private async Task RunDailyJob(DateTimeOffset now)
    {
        await using var host = api.WithWebHostBuilder(b => b.ConfigureTestServices(s => s.AddSingleton<IClock>(new FixedClock(now))));
        await using var scope = host.Services.CreateAsyncScope();
        var result = await scope.ServiceProvider.GetRequiredService<IDispatcher>().Send(new CheckLicenseExpirationsCommand());
        result.IsSuccess.ShouldBeTrue();
    }

    private async Task<List<(string Type, string Payload)>> OutboxFor(Guid sellerId)
    {
        await using var scope = api.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SellersDbContext>();
        var id = sellerId.ToString();
        var rows = await db.OutboxMessages.Where(m => m.Type.Contains("License")).Select(m => new { m.Type, m.Payload }).ToListAsync();
        return rows.Where(r => r.Payload.Contains(id, StringComparison.Ordinal)).Select(r => (r.Type, r.Payload)).ToList();
    }

    [Fact]
    public async Task CA_WEB_01_Listagem_publica_de_lojas_filtra_aprovadas_em_cidade_aberta()
    {
        var approved = await TestMarket.ApprovedStore(api);
        var (_, draftId, draftClient) = await NewStore();
        var draftProfile = (await draftClient.GetFromJsonAsync<SellerProfileDto>("/api/v1/seller/profile"))!;

        var list = (await api.CreateClient().GetFromJsonAsync<List<PublicSellerCardDto>>("/api/v1/public/sellers"))!;
        list.ShouldContain(s => s.Slug == approved.Slug);
        list.ShouldNotContain(s => s.Slug == draftProfile.Slug);
        draftId.ShouldNotBe(Guid.Empty);

        // RN-WEB-03: página pública traz razão social e CNPJ formatado (Decreto 7.962/2013).
        var detail = (await api.CreateClient().GetFromJsonAsync<PublicSellerDto>($"/api/v1/public/sellers/{approved.Slug}"))!;
        detail.LegalName.ShouldNotBeNullOrWhiteSpace();
        detail.Cnpj.ShouldContain("/");
    }

    [Fact]
    public async Task CA_SEL3_01_Upload_de_logo_e_capa_salva_miniaturas_publicas_e_audita()
    {
        var store = await TestMarket.ApprovedStore(api);

        var logoRes = await store.Owner.PutAsync("/api/v1/seller/logo", FilesTests.Upload(FilesTests.TinyPng(), "logo.png"));
        logoRes.StatusCode.ShouldBe(HttpStatusCode.OK);
        var afterLogo = (await logoRes.Content.ReadFromJsonAsync<SellerProfileDto>())!;
        afterLogo.LogoUrl.ShouldStartWith($"/api/v1/files/public/sellers/{store.SellerId:N}/logo/");
        afterLogo.LogoThumbUrl.ShouldEndWith("_thumb.jpg");

        var coverRes = await store.Owner.PutAsync("/api/v1/seller/cover", FilesTests.Upload(FilesTests.TinyPng(), "capa.png"));
        coverRes.StatusCode.ShouldBe(HttpStatusCode.OK);
        var afterCover = (await coverRes.Content.ReadFromJsonAsync<SellerProfileDto>())!;
        afterCover.CoverUrl.ShouldStartWith($"/api/v1/files/public/sellers/{store.SellerId:N}/cover/");
        afterCover.CoverThumbUrl.ShouldEndWith("_thumb.jpg");

        var anon = api.CreateClient();
        (await anon.GetAsync(afterCover.LogoUrl!)).StatusCode.ShouldBe(HttpStatusCode.OK);
        var logoThumb = await anon.GetAsync(afterCover.LogoThumbUrl!);
        logoThumb.StatusCode.ShouldBe(HttpStatusCode.OK);
        logoThumb.Content.Headers.ContentType!.MediaType.ShouldBe("image/jpeg");
        (await anon.GetAsync(afterCover.CoverUrl!)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await anon.GetAsync(afterCover.CoverThumbUrl!)).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task CA_SEL3_02_Imagem_invalida_ou_grande_demais_e_recusada()
    {
        var store = await TestMarket.ApprovedStore(api);

        var fake = await store.Owner.PutAsync("/api/v1/seller/logo", FilesTests.Upload("isto nao e imagem"u8.ToArray(), "logo.png"));
        fake.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await CodeOf(fake)).ShouldBe("sellers.image_invalid");

        var pdf = await store.Owner.PutAsync("/api/v1/seller/cover", FilesTests.Upload("%PDF-1.4\n%mawi\n"u8.ToArray(), "capa.pdf", "application/pdf"));
        pdf.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await CodeOf(pdf)).ShouldBe("sellers.image_invalid");

        var tooBig = new byte[(5 * 1024 * 1024) + 64];
        var oversized = await store.Owner.PutAsync("/api/v1/seller/logo", FilesTests.Upload(tooBig, "enorme.png"));
        oversized.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await CodeOf(oversized)).ShouldBe("files.too_big");

        var profile = (await store.Owner.GetFromJsonAsync<SellerProfileDto>("/api/v1/seller/profile"))!;
        profile.LogoUrl.ShouldBeNull();
        profile.CoverUrl.ShouldBeNull();
    }

    [Fact]
    public async Task CA_SEL3_03_Substituir_e_remover_logo_e_capa_apaga_arquivos_antigos()
    {
        var store = await TestMarket.ApprovedStore(api);
        var anon = api.CreateClient();

        var first = (await (await store.Owner.PutAsync("/api/v1/seller/logo", FilesTests.Upload(FilesTests.TinyPng(), "v1.png"))).Content.ReadFromJsonAsync<SellerProfileDto>())!;
        var second = (await (await store.Owner.PutAsync("/api/v1/seller/logo", FilesTests.Upload(FilesTests.TinyPng(), "v2.png"))).Content.ReadFromJsonAsync<SellerProfileDto>())!;
        second.LogoUrl.ShouldNotBe(first.LogoUrl);
        (await anon.GetAsync(first.LogoUrl!)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await anon.GetAsync(first.LogoThumbUrl!)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await anon.GetAsync(second.LogoUrl!)).StatusCode.ShouldBe(HttpStatusCode.OK);

        var removed = await store.Owner.DeleteAsync("/api/v1/seller/logo");
        removed.StatusCode.ShouldBe(HttpStatusCode.OK);
        var afterDelete = (await removed.Content.ReadFromJsonAsync<SellerProfileDto>())!;
        afterDelete.LogoUrl.ShouldBeNull();
        afterDelete.LogoThumbUrl.ShouldBeNull();
        (await anon.GetAsync(second.LogoUrl!)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await anon.GetAsync(second.LogoThumbUrl!)).StatusCode.ShouldBe(HttpStatusCode.NotFound);

        // Idempotente quando já removido.
        (await store.Owner.DeleteAsync("/api/v1/seller/logo")).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task CA_SEL3_04_Atendente_nao_pode_alterar_logo_nem_capa()
    {
        var store = await TestMarket.ApprovedStore(api);
        var (attendant, _) = await TestMarket.Member(api, store, "attendant");

        var putLogo = await attendant.PutAsync("/api/v1/seller/logo", FilesTests.Upload(FilesTests.TinyPng(), "logo.png"));
        putLogo.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await CodeOf(putLogo)).ShouldBe("sellers.role_forbidden");

        var deleteCover = await attendant.DeleteAsync("/api/v1/seller/cover");
        deleteCover.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await CodeOf(deleteCover)).ShouldBe("sellers.role_forbidden");

        // Gerente pode alterar normalmente.
        var (manager, _) = await TestMarket.Member(api, store, "manager");
        (await manager.PutAsync("/api/v1/seller/logo", FilesTests.Upload(FilesTests.TinyPng(), "logo.png"))).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task CA_SEL3_05_Loja_em_analise_nao_permite_alterar_logo_ou_capa()
    {
        var (_, _, client) = await NewStore();
        (await client.PostAsync("/api/v1/seller/submit", null)).StatusCode.ShouldBe(HttpStatusCode.Accepted);

        var put = await client.PutAsync("/api/v1/seller/logo", FilesTests.Upload(FilesTests.TinyPng(), "logo.png"));
        put.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await CodeOf(put)).ShouldBe("sellers.not_editable");

        var del = await client.DeleteAsync("/api/v1/seller/cover");
        del.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await CodeOf(del)).ShouldBe("sellers.not_editable");
    }

    [Fact]
    public async Task CA_SEL3_06_Vitrine_publica_cardapio_e_backoffice_expoem_logo_e_capa()
    {
        var store = await TestMarket.ApprovedStore(api);
        var profile = (await (await store.Owner.PutAsync("/api/v1/seller/logo", FilesTests.Upload(FilesTests.TinyPng(), "logo.png"))).Content.ReadFromJsonAsync<SellerProfileDto>())!;
        profile = (await (await store.Owner.PutAsync("/api/v1/seller/cover", FilesTests.Upload(FilesTests.TinyPng(), "capa.png"))).Content.ReadFromJsonAsync<SellerProfileDto>())!;

        var anon = api.CreateClient();
        var cards = (await anon.GetFromJsonAsync<List<PublicSellerCardDto>>("/api/v1/public/sellers"))!;
        var card = cards.Single(c => c.Slug == store.Slug);
        card.LogoThumbUrl.ShouldBe(profile.LogoThumbUrl);
        card.CoverThumbUrl.ShouldBe(profile.CoverThumbUrl);

        var publicSeller = (await anon.GetFromJsonAsync<PublicSellerDto>($"/api/v1/public/sellers/{store.Slug}"))!;
        publicSeller.LogoUrl.ShouldBe(profile.LogoUrl);
        publicSeller.CoverUrl.ShouldBe(profile.CoverUrl);

        var menu = (await anon.GetFromJsonAsync<PublicMenuDto>($"/api/v1/public/sellers/{store.Slug}/menu"))!;
        menu.LogoUrl.ShouldBe(profile.LogoUrl);
        menu.LogoThumbUrl.ShouldBe(profile.LogoThumbUrl);
        menu.CoverUrl.ShouldBe(profile.CoverUrl);
        menu.CoverThumbUrl.ShouldBe(profile.CoverThumbUrl);

        var review = (await Operator().GetFromJsonAsync<SellerReviewDetailDto>($"/api/v1/admin/sellers/{store.SellerId}"))!;
        review.LogoUrl.ShouldBe(profile.LogoUrl);
        review.CoverUrl.ShouldBe(profile.CoverUrl);
        review.Seller.LogoThumbUrl.ShouldBe(profile.LogoThumbUrl);
    }
}
