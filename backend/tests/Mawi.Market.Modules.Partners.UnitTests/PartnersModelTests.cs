using System.Security.Cryptography;
using System.Text;
using Mawi.Market.Modules.Partners.Contracts;
using Mawi.Market.Modules.Partners.Domain;
using Shouldly;

namespace Mawi.Market.Modules.Partners.UnitTests;

public sealed class PartnersModelTests
{
    [Fact]
    public void RN_PRT_03_Pkce_S256_valida_verifier_correto_e_rejeita_adulterado()
    {
        var verifier = "dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk1234567890";
        var challenge = PartnerCrypto.Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));

        PartnerCrypto.IsValidCodeChallenge(challenge).ShouldBeTrue();
        PartnerCrypto.VerifyPkceS256(verifier, challenge).ShouldBeTrue();
        PartnerCrypto.VerifyPkceS256(verifier + "x", challenge).ShouldBeFalse();
        PartnerCrypto.VerifyPkceS256("curto", challenge).ShouldBeFalse();
    }

    [Fact]
    public void RN_PRT_02_Hash_de_client_secret_com_PBKDF2_verifica_correto_e_rejeita_invalido()
    {
        var secret = PartnerCrypto.GenerateToken("mawi_sec_");
        var hash = PartnerCrypto.HashClientSecret(secret);

        hash.ShouldNotBe(secret);
        hash.StartsWith("v1$", StringComparison.Ordinal).ShouldBeTrue();
        PartnerCrypto.VerifyClientSecret(secret, hash).ShouldBeTrue();
        PartnerCrypto.VerifyClientSecret(secret + "a", hash).ShouldBeFalse();
    }

    [Fact]
    public void RN_PRT_06_Assinatura_HMAC_SHA256_protege_integridade_e_anti_replay()
    {
        var secret = PartnerCrypto.GenerateToken("whsec_");
        var now = new DateTimeOffset(2026, 12, 15, 22, 0, 0, TimeSpan.Zero);
        var body = """{"event":"order.created","orderId":"123"}""";

        var header = PartnerCrypto.SignWebhook(secret, now.ToUnixTimeSeconds(), body);

        PartnerCrypto.VerifyWebhookSignature(secret, header, body, now.AddSeconds(60)).ShouldBeTrue();
        PartnerCrypto.VerifyWebhookSignature(secret, header, body + " ", now.AddSeconds(60)).ShouldBeFalse();
        PartnerCrypto.VerifyWebhookSignature(secret, header, body, now.AddMinutes(10)).ShouldBeFalse();
        PartnerCrypto.VerifyWebhookSignature("outro-segredo", header, body, now).ShouldBeFalse();
    }

    [Fact]
    public void RN_PRT_06_Backoff_exponencial_respeita_janela_de_24_horas()
    {
        var start = new DateTimeOffset(2026, 12, 15, 0, 0, 0, TimeSpan.Zero);
        var expires = start.AddHours(24);

        var next1 = WebhookBackoff.NextAttemptAfterFailure(1, 8, start, expires);
        next1.ShouldBe(start.AddMinutes(1));

        var next2 = WebhookBackoff.NextAttemptAfterFailure(2, 8, start, expires);
        next2.ShouldBe(start.AddMinutes(5));

        var expired = WebhookBackoff.NextAttemptAfterFailure(7, 8, expires.AddMinutes(-10), expires);
        expired.ShouldBeNull();

        var exhausted = WebhookBackoff.NextAttemptAfterFailure(8, 8, start, expires);
        exhausted.ShouldBeNull();
    }

    [Fact]
    public void RN_PRT_03_Aplicacao_rejeita_http_em_producao_e_escopos_desconhecidos()
    {
        var now = DateTimeOffset.UtcNow;

        var httpInProd = PartnerApplication.Create(
            "ERP Teste",
            "erp-teste",
            null,
            ["http://localhost:4000/cb"],
            [PartnerScopeNames.CatalogWrite],
            null,
            allowHttpLocalhost: false,
            now);
        httpInProd.IsFailure.ShouldBeTrue();
        httpInProd.Error.Code.ShouldBe(PartnersErrors.RedirectUrisInvalid.Code);

        var badScope = PartnerApplication.Create(
            "ERP Teste",
            "erp-teste",
            null,
            ["https://erp.example.com/cb"],
            ["admin:all"],
            "https://erp.example.com/wh",
            allowHttpLocalhost: false,
            now);
        badScope.IsFailure.ShouldBeTrue();
        badScope.Error.Code.ShouldBe(PartnersErrors.ScopesInvalid.Code);

        var ok = PartnerApplication.Create(
            "ERP Teste",
            "erp-teste",
            "Integrador de teste",
            ["https://erp.example.com/cb"],
            [PartnerScopeNames.CatalogWrite, PartnerScopeNames.OrdersRead],
            "https://erp.example.com/wh",
            allowHttpLocalhost: false,
            now);
        ok.IsSuccess.ShouldBeTrue();
        ok.Value.App.ClientId.ShouldStartWith("mawi_app_");
        ok.Value.PlainClientSecret.ShouldStartWith("mawi_sec_");
        ok.Value.PlainWebhookSecret.ShouldStartWith("whsec_");
    }
}
