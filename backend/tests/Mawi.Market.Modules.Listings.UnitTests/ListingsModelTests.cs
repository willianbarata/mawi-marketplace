using Mawi.Market.Modules.Listings.Domain;
using Shouldly;

namespace Mawi.Market.Modules.Listings.UnitTests;

public sealed class ListingsModelTests
{
    private static readonly DateTimeOffset Now = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);

    private static ListingDraft SampleDraft(
        string title = "Bicicleta aro 29 alumínio",
        long? priceCents = 120_000,
        double? lat = -22.315678,
        double? lng = -49.065432) => new(
            Guid.NewGuid(),
            Guid.NewGuid(),
            title,
            "Bicicleta revisada com freios a disco e pneus novos, retirada no bairro.",
            priceCents,
            ListingCondition.LikeNew,
            true,
            new Dictionary<string, string> { ["marca"] = "Caloi" },
            "Cidade Exemplo",
            "SP",
            "Jardim América",
            lat,
            lng);

    [Fact]
    public void Coordenadas_sao_arredondadas_para_2_casas_decimais_RN_CLS_06()
    {
        var listing = Listing.CreateDraft(Guid.NewGuid(), SampleDraft(lat: -22.315678, lng: -49.065432), Now).Value;

        listing.ApproxLatitude.ShouldBe(-22.32);
        listing.ApproxLongitude.ShouldBe(-49.07);
    }

    [Fact]
    public void Limite_de_10_fotos_e_reordenacao_de_capa_RN_CLS_01()
    {
        var listing = Listing.CreateDraft(Guid.NewGuid(), SampleDraft(), Now).Value;
        var ids = new List<Guid>();
        for (var i = 0; i < Listing.MaxPhotos; i++)
        {
            var id = Guid.NewGuid();
            ids.Add(id);
            listing.AddPhoto(new ListingPhoto(id, $"k{i}", $"t{i}", $"h{i}", i), Now).IsSuccess.ShouldBeTrue();
        }

        // 11ª foto falha
        var overflow = listing.AddPhoto(new ListingPhoto(Guid.NewGuid(), "k10", "t10", "h10", 10), Now);
        overflow.IsFailure.ShouldBeTrue();
        overflow.Error.ShouldBe(ListingsErrors.PhotosLimit);

        // Reordenar coloca a última como capa (posição 0)
        var reversed = ids.AsEnumerable().Reverse().ToList();
        listing.ReorderPhotos(reversed, Now).IsSuccess.ShouldBeTrue();
        listing.Photos[0].Id.ShouldBe(ids[^1]);
        listing.Photos[0].Position.ShouldBe(0);
    }

    [Fact]
    public void Validade_60_dias_e_renovacao_gratuita_unica_RN_CLS_02()
    {
        var listing = Listing.CreateDraft(Guid.NewGuid(), SampleDraft(), Now).Value;
        listing.ApproveAndPublish(Now, Listing.DefaultValidityDays).IsSuccess.ShouldBeTrue();
        listing.ExpiresAt.ShouldBe(Now.AddDays(60));

        // Muito cedo para renovar (faltam 30 dias)
        var early = listing.RenewFree(Now.AddDays(30), validityDays: 60, windowDays: 7);
        early.IsFailure.ShouldBeTrue();
        early.Error.ShouldBe(ListingsErrors.RenewTooEarly);

        // Expira aos 60 dias e renova gratuitamente 1 vez
        listing.MarkExpired(Now.AddDays(60));
        listing.Status.ShouldBe(ListingStatus.Expired);

        var renewed = listing.RenewFree(Now.AddDays(61), validityDays: 60, windowDays: 7);
        renewed.IsSuccess.ShouldBeTrue();
        listing.Status.ShouldBe(ListingStatus.Published);
        listing.RenewCount.ShouldBe(1);
        listing.ExpiresAt.ShouldBe(Now.AddDays(121));

        // Segunda renovação gratuita negada
        var second = listing.RenewFree(Now.AddDays(120), validityDays: 60, windowDays: 7);
        second.IsFailure.ShouldBeTrue();
        second.Error.ShouldBe(ListingsErrors.FreeRenewalExhausted);
    }

    [Fact]
    public void Edicao_detecta_reducao_de_preco_e_mudanca_de_conteudo_sensivel()
    {
        var listing = Listing.CreateDraft(Guid.NewGuid(), SampleDraft(priceCents: 200_000), Now).Value;
        listing.ApproveAndPublish(Now).IsSuccess.ShouldBeTrue();

        // Apenas baixar o preço não exige reavaliação e registra PreviousPriceCents
        var dropResult = listing.Update(SampleDraft(priceCents: 150_000), Now.AddHours(1));
        dropResult.IsSuccess.ShouldBeTrue();
        dropResult.Value.PriceDropped.ShouldBeTrue();
        dropResult.Value.OldPriceCents.ShouldBe(200_000);
        dropResult.Value.TitleChanged.ShouldBeFalse();
        listing.PreviousPriceCents.ShouldBe(200_000);

        // Alterar título marca TitleChanged = true
        var titleResult = listing.Update(SampleDraft(title: "Bicicleta profissional aro 29 nova", priceCents: 150_000), Now.AddHours(2));
        titleResult.IsSuccess.ShouldBeTrue();
        titleResult.Value.PriceDropped.ShouldBeFalse();
        titleResult.Value.TitleChanged.ShouldBeTrue();
    }

    [Fact]
    public void Similaridade_Jaccard_detecta_titulos_quase_iguais_RN_CLS_04()
    {
        var same = ListingTextSimilarity.Jaccard("iPhone 13 Pro 256GB Seminovo!", "iphone 13 pro 256gb seminovo");
        same.ShouldBe(1.0);

        var near = ListingTextSimilarity.Jaccard("Mesa de jantar madeira maciça seis lugares", "Mesa jantar madeira maciça seis lugares");
        near.ShouldBeGreaterThanOrEqualTo(0.85);

        var diff = ListingTextSimilarity.Jaccard("Bicicleta aro 29 alumínio", "Geladeira frost free inox");
        diff.ShouldBeLessThan(0.3);
    }

    [Fact]
    public void Transicoes_de_estado_pausar_retomar_vender_e_remover()
    {
        var listing = Listing.CreateDraft(Guid.NewGuid(), SampleDraft(), Now).Value;
        listing.Pause(Now).IsFailure.ShouldBeTrue();

        listing.ApproveAndPublish(Now).IsSuccess.ShouldBeTrue();
        listing.Pause(Now.AddHours(1)).IsSuccess.ShouldBeTrue();
        listing.Status.ShouldBe(ListingStatus.Paused);

        listing.Resume(Now.AddHours(2)).IsSuccess.ShouldBeTrue();
        listing.Status.ShouldBe(ListingStatus.Published);

        var buyerId = Guid.NewGuid();
        listing.MarkSold(buyerId, Now.AddHours(3)).IsSuccess.ShouldBeTrue();
        listing.Status.ShouldBe(ListingStatus.Sold);
        listing.SoldToAccountId.ShouldBe(buyerId);

        // Não pode mais pausar ou editar depois de vendido
        listing.Pause(Now.AddHours(4)).IsFailure.ShouldBeTrue();
        listing.Update(SampleDraft(), Now.AddHours(4)).IsFailure.ShouldBeTrue();
    }

    [Fact]
    public void Alerta_de_busca_salva_faz_matching_de_texto_preco_cidade_e_exclui_dono_SPEC_CLS_002()
    {
        var buyerId = Guid.NewGuid();
        var sellerId = Guid.NewGuid();
        var catId = Guid.NewGuid();
        var alert = SavedSearchAlert.Create(
            buyerId,
            "Bikes baratas",
            "bicicleta",
            catId,
            "Cidade Exemplo",
            "SP",
            50_000,
            130_000,
            "like_new",
            Now).Value;

        var matching = Listing.CreateDraft(sellerId, new ListingDraft(
            catId, catId, "Bicicleta aro 29 alumínio", "Revisada com freios a disco e pneus novos.",
            110_000, ListingCondition.LikeNew, true, new Dictionary<string, string>(), "Cidade Exemplo", "SP", "Centro", null, null), Now).Value;
        alert.Matches(matching, "like_new").ShouldBeTrue();

        // Mesmo dono não dispara
        var own = Listing.CreateDraft(buyerId, new ListingDraft(
            catId, catId, "Bicicleta aro 29 alumínio", "Revisada com freios a disco e pneus novos.",
            110_000, ListingCondition.LikeNew, true, new Dictionary<string, string>(), "Cidade Exemplo", "SP", "Centro", null, null), Now).Value;
        alert.Matches(own, "like_new").ShouldBeFalse();

        // Acima do teto não dispara
        var expensive = Listing.CreateDraft(sellerId, new ListingDraft(
            catId, catId, "Bicicleta aro 29 carbono", "Muito leve, revisada e pronta para trilhas.",
            250_000, ListingCondition.LikeNew, true, new Dictionary<string, string>(), "Cidade Exemplo", "SP", "Centro", null, null), Now).Value;
        alert.Matches(expensive, "like_new").ShouldBeFalse();
    }

    [Fact]
    public void Favorito_deduplica_notificacao_de_queda_de_preco_RN_CLS_05()
    {
        var fav = ListingFavorite.Create(Guid.NewGuid(), Guid.NewGuid(), Now);

        fav.ShouldNotifyPriceDrop(40_000).ShouldBeTrue();
        fav.MarkPriceNotified(40_000);
        fav.ShouldNotifyPriceDrop(40_000).ShouldBeFalse();
        fav.ShouldNotifyPriceDrop(45_000).ShouldBeFalse();
        fav.ShouldNotifyPriceDrop(35_000).ShouldBeTrue();
    }
}
