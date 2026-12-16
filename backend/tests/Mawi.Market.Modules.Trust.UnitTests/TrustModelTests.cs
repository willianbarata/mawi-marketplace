using Mawi.Market.Modules.Trust.Domain;
using Shouldly;

namespace Mawi.Market.Modules.Trust.UnitTests;

public sealed class TrustModelTests
{
    [Fact]
    public void Normalizador_remove_acentos_e_combina_palavras_inteiras_RN_TNS_01()
    {
        var text = TrustTextNormalizer.Normalize("Vendo Revólver antigo em ótimo estado!");
        TrustTextNormalizer.ContainsTerm(text, "revolver").ShouldBeTrue();
        // Não deve dar falso positivo em substring dentro de outra palavra
        var safe = TrustTextNormalizer.Normalize("Bola de futebol profissional");
        TrustTextNormalizer.ContainsTerm(safe, "ola").ShouldBeFalse();
    }

    [Fact]
    public void Analisador_de_texto_alerta_pagamento_fora_link_e_telefone_sem_bloquear_CA_TNS_02()
    {
        var result = TextSafetyRules.Analyze("Oi, me paga por fora no Pix que envio pelo whats (11) 98888-7777 ou https://golpe.example");

        result.Allowed.ShouldBeTrue();
        result.Alerts.Select(a => a.Code).ShouldContain("off_platform_payment");
        result.Alerts.Select(a => a.Code).ShouldContain("external_link");
        result.Alerts.Select(a => a.Code).ShouldContain("external_contact");
    }

    [Fact]
    public void Analisador_de_texto_limpo_nao_emite_alertas()
    {
        var result = TextSafetyRules.Analyze("Olá! O produto ainda está disponível para retirada no Centro?");
        result.Allowed.ShouldBeTrue();
        result.Alerts.ShouldBeEmpty();
    }

    [Fact]
    public void Detector_de_preco_absurdo_dispara_por_mediana_e_por_piso_CA_TNS_01()
    {
        // Por mediana da categoria: mediana = 200_000 (R$ 2.000), preço = 30_000 (R$ 300 = 85% abaixo)
        var byMedian = PriceAnomalyRules.Evaluate("Celular seminovo", 30_000, [180_000, 200_000, 220_000], maxRatioBelowMedian: 0.25, minSampleSize: 3);
        byMedian.IsAnomaly.ShouldBeTrue();
        byMedian.ReferenceCents.ShouldBe(200_000);

        // Preço normal (R$ 1.800) não dispara
        var normal = PriceAnomalyRules.Evaluate("Celular seminovo", 180_000, [180_000, 200_000, 220_000], maxRatioBelowMedian: 0.25, minSampleSize: 3);
        normal.IsAnomaly.ShouldBeFalse();

        // Mesmo sem amostra suficiente na categoria, "iPhone 15 lacrado" por R$ 300 dispara piso de alto valor
        var byFloor = PriceAnomalyRules.Evaluate("iPhone 15 lacrado", 30_000, [], maxRatioBelowMedian: 0.25, minSampleSize: 3);
        byFloor.IsAnomaly.ShouldBeTrue();
    }

    [Fact]
    public void Hash_de_identificadores_normaliza_digitos_para_telefone_e_cpf_RN_TNS_06()
    {
        var h1 = TrustTextNormalizer.HashIdentifier(BanIdentifierKind.Phone, "(11) 99999-8888");
        var h2 = TrustTextNormalizer.HashIdentifier(BanIdentifierKind.Phone, "11999998888");
        h1.ShouldBe(h2);
        h1.Length.ShouldBe(64);

        var c1 = TrustTextNormalizer.HashIdentifier(BanIdentifierKind.Cpf, "123.456.789-01");
        var c2 = TrustTextNormalizer.HashIdentifier(BanIdentifierKind.Cpf, "12345678901");
        c1.ShouldBe(c2);
    }

    [Fact]
    public void Termo_proibido_incrementa_versao_ao_editar_e_desativar_RN_TNS_02()
    {
        var now = DateTimeOffset.UtcNow;
        var term = ProhibitedTerm.Create("arma falsa", "armas", ProhibitedSeverity.Block, "Proibido.", now).Value;
        term.Version.ShouldBe(1);

        term.Update("arma falsa", "armas", ProhibitedSeverity.Review, "Revisar manualmente.", true, now.AddMinutes(5)).IsSuccess.ShouldBeTrue();
        term.Version.ShouldBe(2);
        term.Severity.ShouldBe(ProhibitedSeverity.Review);

        term.Deactivate(now.AddMinutes(10));
        term.Version.ShouldBe(3);
        term.Active.ShouldBeFalse();
    }
}
