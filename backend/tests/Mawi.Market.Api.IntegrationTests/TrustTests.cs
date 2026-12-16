using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Mawi.Market.Modules.Identity.Application;
using Mawi.Market.Modules.Identity.Infrastructure;
using Mawi.Market.Modules.Listings.Application;
using Mawi.Market.Modules.Listings.Domain;
using Mawi.Market.Modules.Listings.Infrastructure.Persistence;
using Mawi.Market.Modules.Taxonomy.Application;
using Mawi.Market.Modules.Trust.Application;
using Mawi.Market.Modules.Trust.Contracts;
using Shouldly;
using SkiaSharp;

namespace Mawi.Market.Api.IntegrationTests;

/// <summary>Critérios de aceite da SPEC-TNS-001 (Etapa 19 — Módulo trust: moderação, denúncias, proibidos e bloqueios).</summary>
[Collection(ApiCollection.Name)]
public sealed class TrustTests(ApiFactory api)
{
    private static async Task<Guid> ClassifiedsCategoryIdAsync(ApiFactory api, string name)
    {
        var nodes = (await api.CreateClient().GetFromJsonAsync<List<CategoryNodeDto>>("/api/v1/public/categories?vertical=classifieds"))!;
        return nodes.SelectMany(n => n.Children.Prepend(n)).First(n => n.Name == name).Id;
    }

    private static byte[] MakePng(byte r, byte g, byte b)
    {
        using var bmp = new SKBitmap(32, 32);
        using (var canvas = new SKCanvas(bmp))
        {
            canvas.Clear(new SKColor(r, g, b));
        }

        using var img = SKImage.FromBitmap(bmp);
        using var data = img.Encode(SKEncodedImageFormat.Png, 90);
        return data.ToArray();
    }

    private static async Task<MyListingDto> CreateDraftWithPhotoAsync(
        HttpClient seller,
        Guid categoryId,
        string title,
        string description,
        long priceCents,
        Dictionary<string, string>? attributes = null,
        byte colorSeed = 60)
    {
        var create = await seller.PostAsJsonAsync("/api/v1/me/listings", new
        {
            categoryId,
            title,
            description,
            priceCents,
            condition = "like_new",
            acceptsTrade = false,
            attributes = attributes ?? new Dictionary<string, string>(),
            city = "Cidade Exemplo",
            state = "SP",
            district = "Centro",
        });
        create.StatusCode.ShouldBe(HttpStatusCode.Created);
        var draft = (await create.Content.ReadFromJsonAsync<MyListingDto>())!;

        using var form = new MultipartFormDataContent();
        var content = new ByteArrayContent(MakePng(colorSeed, (byte)(colorSeed + 30), (byte)(colorSeed + 80)));
        content.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        form.Add(content, "file", "foto.png");
        (await seller.PostAsync($"/api/v1/me/listings/{draft.Id}/photos", form)).StatusCode.ShouldBe(HttpStatusCode.OK);
        return draft;
    }

    private static string ValidCpf(int seed)
    {
        var d = new int[11];
        var v = 100_000_000 + (Math.Abs(seed) % 899_999_999);
        for (var i = 8; i >= 0; i--)
        {
            d[i] = v % 10;
            v /= 10;
        }

        if (d.Take(9).Distinct().Count() == 1)
        {
            d[8] = (d[8] + 1) % 10;
        }

        var sum1 = 0;
        for (var i = 0; i < 9; i++)
        {
            sum1 += d[i] * (10 - i);
        }

        var r1 = sum1 % 11;
        d[9] = r1 < 2 ? 0 : 11 - r1;

        var sum2 = 0;
        for (var i = 0; i < 10; i++)
        {
            sum2 += d[i] * (11 - i);
        }

        var r2 = sum2 % 11;
        d[10] = r2 < 2 ? 0 : 11 - r2;
        return string.Concat(d);
    }

    [Fact]
    public async Task CA_TNS_01_Preco_muito_abaixo_da_mediana_vai_para_fila_humana()
    {
        await TestCities.ExampleCityOpen(api);
        var cat = await ClassifiedsCategoryIdAsync(api, "Celulares e eletrônicos");

        // Anúncio "iPhone 15 lacrado" a R$ 300 (30.000 centavos) cai na fila humana (under_review) e não fica visível
        var seller = await TestMarket.Consumer(api);
        var draft = await CreateDraftWithPhotoAsync(
            seller,
            cat,
            "iPhone 15 lacrado 128GB",
            "Aparelho lacrado na caixa, entrega imediata no centro.",
            30_000,
            new Dictionary<string, string> { ["marca"] = "Apple" },
            colorSeed: 12);

        var pubResp = await seller.PostAsync($"/api/v1/me/listings/{draft.Id}/publish", null);
        pubResp.StatusCode.ShouldBe(HttpStatusCode.OK);
        var published = (await pubResp.Content.ReadFromJsonAsync<MyListingDto>())!;
        published.Status.ShouldBe("under_review");

        // Não aparece na vitrine pública
        (await api.CreateClient().GetAsync($"/api/v1/public/listings/{published.Slug}")).StatusCode.ShouldBe(HttpStatusCode.NotFound);

        // Aparece na fila humana do Backoffice com rule = "price_anomaly" e SLA
        var mod = TestMarket.WithPermissions(api, TrustPermissions.Moderate);
        var cases = (await mod.GetFromJsonAsync<List<ModerationCaseDto>>("/api/v1/admin/trust/cases?status=open"))!;
        var item = cases.Single(c => c.TargetId == draft.Id);
        item.RuleCode.ShouldBe("price_anomaly");
        item.Priority.ShouldBe("high");
        item.SlaDueAt.ShouldBeGreaterThan(DateTimeOffset.UtcNow);

        // Operador decide aprovar → anúncio vai à vitrine e decisão fica auditada (RN-TNS-05)
        var decide = await mod.PostAsJsonAsync($"/api/v1/admin/trust/cases/{item.Id}/decide", new { action = "approve", reason = "Anunciante comprovou ser carcaça para peças." });
        decide.StatusCode.ShouldBe(HttpStatusCode.OK);

        (await api.CreateClient().GetAsync($"/api/v1/public/listings/{published.Slug}")).StatusCode.ShouldBe(HttpStatusCode.OK);
        var decisions = (await mod.GetFromJsonAsync<List<ModerationDecisionDto>>($"/api/v1/admin/trust/decisions?targetType=listing&targetId={draft.Id}"))!;
        decisions.Any(d => d.Action == "approve").ShouldBeTrue();
    }

    [Fact]
    public async Task CA_TNS_02_Mensagem_pagamento_fora_emite_alerta_sem_bloquear_e_grava_sinal()
    {
        var senderTokens = await TestMarket.Login(api, TestMarket.NewPhone(), "consumer");
        var sender = TestMarket.As(api, senderTokens.AccessToken);

        var resp = await sender.PostAsJsonAsync("/api/v1/trust/analyze-text", new
        {
            text = "Oi amigo, me paga por fora no Pix agora que eu já separo",
            context = "chat",
        });
        resp.StatusCode.ShouldBe(HttpStatusCode.OK);
        var analysis = (await resp.Content.ReadFromJsonAsync<TextSafetyResult>())!;
        analysis.Allowed.ShouldBeTrue();
        analysis.Alerts.Select(a => a.Code).ShouldContain("off_platform_payment");

        // Sinal de risco fica registrado no histórico da conta
        var mod = TestMarket.WithPermissions(api, TrustPermissions.Moderate);
        var signals = (await mod.GetFromJsonAsync<List<RiskSignalDto>>($"/api/v1/admin/trust/risk-signals?accountId={senderTokens.AccountId}"))!;
        signals.Any(s => s.Kind == "chat_safety_alert" && s.DetailsJson.Contains("off_platform_payment")).ShouldBeTrue();
    }

    [Fact]
    public async Task CA_TNS_03_Termo_proibido_recusa_anuncio_e_lista_e_versionada_no_backoffice()
    {
        await TestCities.ExampleCityOpen(api);
        var cat = await ClassifiedsCategoryIdAsync(api, "Esportes e lazer");
        var manager = TestMarket.WithPermissions(api, TrustPermissions.Manage);

        // Cadastra termo dinâmico no Backoffice e atualiza → versão 1 -> 2 com histórico imutável (RN-TNS-02)
        var uniqueTerm = $"produto_proibido_{Random.Shared.Next(1000, 9999)}";
        var created = (await (await manager.PostAsJsonAsync("/api/v1/admin/trust/prohibited-terms", new
        {
            term = uniqueTerm,
            categoryGroup = "regulamentado",
            severity = "block",
            reasonMessage = "Item restrito pelas normas do MAWI.",
        })).Content.ReadFromJsonAsync<ProhibitedTermDto>())!;
        created.Version.ShouldBe(1);

        var updated = (await (await manager.PutAsJsonAsync($"/api/v1/admin/trust/prohibited-terms/{created.Id}", new
        {
            term = uniqueTerm,
            categoryGroup = "regulamentado",
            severity = "block",
            reasonMessage = "Item proibido atualizado na versão 2.",
            active = true,
        })).Content.ReadFromJsonAsync<ProhibitedTermDto>())!;
        updated.Version.ShouldBe(2);

        var history = (await manager.GetFromJsonAsync<List<ProhibitedTermHistoryDto>>($"/api/v1/admin/trust/prohibited-terms/{created.Id}/history"))!;
        history.Count.ShouldBe(2);

        // Anunciante tenta publicar anúncio contendo o termo → vira rejected com motivo e nunca vai à vitrine (RN-TNS-01)
        var seller = await TestMarket.Consumer(api);
        var draft = await CreateDraftWithPhotoAsync(
            seller,
            cat,
            $"Oferta especial {uniqueTerm}",
            "Descrição completa de um item com termo bloqueado.",
            25_000,
            colorSeed: 45);
        var pub = (await (await seller.PostAsync($"/api/v1/me/listings/{draft.Id}/publish", null))
            .Content.ReadFromJsonAsync<MyListingDto>())!;
        pub.Status.ShouldBe("rejected");
        (pub.RejectionReason ?? string.Empty).ShouldContain("versão 2");
        (await api.CreateClient().GetAsync($"/api/v1/public/listings/{pub.Slug}")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task CA_TNS_04_Tres_denuncias_distintas_despublicam_e_recurso_aprovado_republica()
    {
        await TestCities.ExampleCityOpen(api);
        var cat = await ClassifiedsCategoryIdAsync(api, "Infantil");
        var seller = await TestMarket.Consumer(api);

        var draft = await CreateDraftWithPhotoAsync(
            seller,
            cat,
            "Carrinho de bebê dobrável seminovo",
            "Carrinho completo com capa de chuva, pouco uso, retirada no Centro.",
            48_000,
            colorSeed: 88);
        var published = (await (await seller.PostAsync($"/api/v1/me/listings/{draft.Id}/publish", null))
            .Content.ReadFromJsonAsync<MyListingDto>())!;
        published.Status.ShouldBe("published");

        // 1ª denúncia de usuário A
        var reporterA = await TestMarket.Consumer(api);
        var r1 = await reporterA.PostAsJsonAsync("/api/v1/trust/reports", new { targetType = "listing", targetId = draft.Id, reason = "scam", details = "Suspeito" });
        r1.StatusCode.ShouldBe(HttpStatusCode.Created);
        (await r1.Content.ReadFromJsonAsync<TrustReportResultDto>())!.AutoUnpublished.ShouldBeFalse();

        // 2ª denúncia do MESMO usuário A é recusada (409)
        var dup = await reporterA.PostAsJsonAsync("/api/v1/trust/reports", new { targetType = "listing", targetId = draft.Id, reason = "scam" });
        dup.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await TestMarket.CodeOf(dup)).ShouldBe("trust.already_reported");

        // Denúncia de usuário B (2ª distinta) e C (3ª distinta) → despublica automaticamente (RN-TNS-03)
        var reporterB = await TestMarket.Consumer(api);
        (await reporterB.PostAsJsonAsync("/api/v1/trust/reports", new { targetType = "listing", targetId = draft.Id, reason = "counterfeit" })).StatusCode.ShouldBe(HttpStatusCode.Created);

        var reporterC = await TestMarket.Consumer(api);
        var r3 = await reporterC.PostAsJsonAsync("/api/v1/trust/reports", new { targetType = "listing", targetId = draft.Id, reason = "other", details = "Foto estranha" });
        r3.StatusCode.ShouldBe(HttpStatusCode.Created);
        var r3Dto = (await r3.Content.ReadFromJsonAsync<TrustReportResultDto>())!;
        r3Dto.TotalDistinctReports.ShouldBe(3);
        r3Dto.AutoUnpublished.ShouldBeTrue();

        // Saiu da vitrine pública!
        (await api.CreateClient().GetAsync($"/api/v1/public/listings/{published.Slug}")).StatusCode.ShouldBe(HttpStatusCode.NotFound);

        // Anunciante abre recurso
        var appealResp = await seller.PostAsJsonAsync("/api/v1/me/trust/appeals", new
        {
            listingId = draft.Id,
            justification = "O produto é original, tenho a nota fiscal de compra da loja.",
        });
        appealResp.StatusCode.ShouldBe(HttpStatusCode.Created);
        var appeal = (await appealResp.Content.ReadFromJsonAsync<AppealDto>())!;

        // Moderador aprova recurso → anúncio volta a ficar publicado e histórico registra tudo (RN-TNS-05)
        var mod = TestMarket.WithPermissions(api, TrustPermissions.Moderate);
        var decideAppeal = await mod.PostAsJsonAsync($"/api/v1/admin/trust/appeals/{appeal.Id}/decide", new
        {
            approve = true,
            note = "Nota fiscal verificada, denúncias improcedentes.",
        });
        decideAppeal.StatusCode.ShouldBe(HttpStatusCode.OK);

        (await api.CreateClient().GetAsync($"/api/v1/public/listings/{published.Slug}")).StatusCode.ShouldBe(HttpStatusCode.OK);
        var decisions = (await mod.GetFromJsonAsync<List<ModerationDecisionDto>>($"/api/v1/admin/trust/decisions?targetType=listing&targetId={draft.Id}"))!;
        decisions.Any(d => d.Action == "auto_unpublish" && d.RuleCode == "reports_threshold").ShouldBeTrue();
        decisions.Any(d => d.Action == "appeal_approved").ShouldBeTrue();
    }

    [Fact]
    public async Task CA_TNS_05_Banimento_impede_novo_cadastro_por_telefone_cpf_e_dispositivo()
    {
        var bannedPhone = TestMarket.NewPhone();
        var bannedDevice = $"banned-device-{Guid.NewGuid():N}";
        var bannedCpf = ValidCpf(Random.Shared.Next(1, 800_000_000));

        // Conta faz login no device específico e informa CPF
        var anon = api.CreateClient();
        (await anon.PostAsJsonAsync("/api/v1/auth/otp", new { phone = bannedPhone })).StatusCode.ShouldBe(HttpStatusCode.Accepted);
        var code = api.Services.GetRequiredService<SimulatedOtpOutbox>().LastCodeFor(bannedPhone)!;
        var verify = await anon.PostAsJsonAsync("/api/v1/auth/otp/verify", new { phone = bannedPhone, code, app = "consumer", deviceId = bannedDevice, deviceName = "Phone", platform = "web" });
        verify.StatusCode.ShouldBe(HttpStatusCode.OK);
        var tokens = (await verify.Content.ReadFromJsonAsync<AuthTokens>())!;
        var client = TestMarket.As(api, tokens.AccessToken);
        (await client.PutAsJsonAsync("/api/v1/me/cpf", new { cpf = bannedCpf })).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        // Backoffice bane a conta (RN-TNS-06)
        var manager = TestMarket.WithPermissions(api, TrustPermissions.Manage);
        var banResp = await manager.PostAsJsonAsync("/api/v1/admin/trust/sanctions", new
        {
            accountId = tokens.AccountId,
            kind = "ban",
            reason = "Fraude comprovada em múltiplos anúncios.",
        });
        banResp.StatusCode.ShouldBe(HttpStatusCode.Created);

        // 1) Tentar OTP com o mesmo telefone → 403 identity.account_banned
        var retryPhone = await anon.PostAsJsonAsync("/api/v1/auth/otp", new { phone = bannedPhone });
        retryPhone.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await TestMarket.CodeOf(retryPhone)).ShouldBe("identity.account_banned");

        // 2) Tentar criar nova conta com OUTRO telefone mas o MESMO deviceId → 403 identity.account_banned
        var otherPhone = TestMarket.NewPhone();
        (await anon.PostAsJsonAsync("/api/v1/auth/otp", new { phone = otherPhone })).StatusCode.ShouldBe(HttpStatusCode.Accepted);
        var otherCode = api.Services.GetRequiredService<SimulatedOtpOutbox>().LastCodeFor(otherPhone)!;
        var retryDevice = await anon.PostAsJsonAsync("/api/v1/auth/otp/verify", new { phone = otherPhone, code = otherCode, app = "consumer", deviceId = bannedDevice, deviceName = "Phone", platform = "web" });
        retryDevice.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await TestMarket.CodeOf(retryDevice)).ShouldBe("identity.account_banned");

        // 3) Outra conta limpa tenta cadastrar o MESMO CPF → 403 identity.account_banned
        var cleanUser = await TestMarket.Consumer(api);
        var retryCpf = await cleanUser.PutAsJsonAsync("/api/v1/me/cpf", new { cpf = bannedCpf });
        retryCpf.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await TestMarket.CodeOf(retryCpf)).ShouldBe("identity.account_banned");
    }

    [Fact]
    public async Task CA_TNS_06_Volume_mensal_de_vendas_PF_avisa_em_N_e_bloqueia_em_2N()
    {
        await TestCities.ExampleCityOpen(api);
        var cat = await ClassifiedsCategoryIdAsync(api, "Moda e beleza");
        var sellerTokens = await TestMarket.Login(api, TestMarket.NewPhone(), "consumer");
        var seller = TestMarket.As(api, sellerTokens.AccessToken);

        // Semeia 5 vendas concluídas nos últimos 30 dias (atinge soft limit N = 5)
        await SeedSoldListingsAsync(sellerTokens.AccountId, cat, 5);

        var statusSoft = (await seller.GetFromJsonAsync<MyTrustStatusDto>("/api/v1/me/trust/status"))!;
        statusSoft.MonthlySalesCount.ShouldBe(5);
        statusSoft.ProfessionalHint.ShouldBeTrue();
        statusSoft.ProfessionalRequired.ShouldBeFalse();

        // Em N = 5 ainda publica, mas registra sinal de risco pf_sales_soft_limit
        var allowedDraft = await CreateDraftWithPhotoAsync(
            seller,
            cat,
            "Bolsa de couro caramelo usada",
            "Bolsa muito bonita com alça ajustável e zíper perfeito.",
            12_000,
            colorSeed: 120);
        (await seller.PostAsync($"/api/v1/me/listings/{allowedDraft.Id}/publish", null)).StatusCode.ShouldBe(HttpStatusCode.OK);

        // Semeia +5 vendas (total 10 = 2N) → nova publicação PF é bloqueada com 409 trust.professional_required
        await SeedSoldListingsAsync(sellerTokens.AccountId, cat, 5);
        var blockedDraft = await CreateDraftWithPhotoAsync(
            seller,
            cat,
            "Casaco de lã marinho tamanho G",
            "Casaco quente de inverno usado apenas duas vezes.",
            15_000,
            colorSeed: 140);
        var blockedResp = await seller.PostAsync($"/api/v1/me/listings/{blockedDraft.Id}/publish", null);
        blockedResp.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await TestMarket.CodeOf(blockedResp)).ShouldBe("trust.professional_required");
    }

    [Fact]
    public async Task CA_TNS_07_Isolamento_e_permissoes_de_moderacao()
    {
        var commonUser = await TestMarket.Consumer(api);
        (await commonUser.GetAsync("/api/v1/admin/trust/cases")).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await commonUser.GetAsync("/api/v1/admin/trust/prohibited-terms")).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await commonUser.PostAsJsonAsync("/api/v1/admin/trust/sanctions", new { accountId = Guid.NewGuid(), kind = "warning", reason = "Teste" }))
            .StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    private async Task SeedSoldListingsAsync(Guid ownerAccountId, Guid categoryId, int count)
    {
        await using var scope = api.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ListingsDbContext>();
        var now = DateTimeOffset.UtcNow;
        for (var i = 0; i < count; i++)
        {
            var draft = new ListingDraft(
                categoryId,
                categoryId,
                $"Item vendido teste {Guid.NewGuid():N}"[..36],
                "Item vendido anteriormente para teste de habitualidade PF.",
                10_000,
                ListingCondition.Used,
                false,
                null,
                "Cidade Exemplo",
                "SP",
                "Centro",
                null,
                null);
            var listing = Listing.CreateDraft(ownerAccountId, draft, now.AddDays(-2)).Value;
            listing.ApproveAndPublish(now.AddDays(-2));
            listing.MarkSold(null, now.AddDays(-1));
            listing.ClearDomainEvents();
            db.Listings.Add(listing);
        }

        await db.SaveChangesAsync();
    }
}
