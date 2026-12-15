using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Mawi.Market.Modules.Catalog.Application;
using Mawi.Market.Modules.Sellers.Application;
using Mawi.Market.Modules.Sellers.Contracts;
using Shouldly;

namespace Mawi.Market.Api.IntegrationTests;

/// <summary>Arquivos no S3 (em memória nos testes): fotos do item (SPEC-CAT-001 RN-CAT-01) e documentos da licença (SPEC-SEL-001).</summary>
[Collection(ApiCollection.Name)]
public sealed class FilesTests(ApiFactory api)
{
    /// <summary>PNG 2×2 válido.</summary>
    internal static byte[] TinyPng() => Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAIAAAACCAIAAAD91JpzAAAAEElEQVR4nGP4z8AARAwQCgAf7gP9i18U1AAAAABJRU5ErkJggg==");

    internal static MultipartFormDataContent Upload(byte[] bytes, string name, string contentType = "image/png")
    {
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        return new MultipartFormDataContent { { file, "file", name } };
    }

    [Fact]
    public async Task RN_CAT_01_Foto_do_item_gera_miniatura_e_aparece_no_cardapio_publico()
    {
        var shop = await OrderingTests.Shop(api);
        var owner = shop.Store.Owner;

        var uploaded = await owner.PostAsync($"/api/v1/seller/catalog/items/{shop.Calabresa}/photos", Upload(TinyPng(), "calabresa.png"));
        uploaded.StatusCode.ShouldBe(HttpStatusCode.OK);
        var photo = (await uploaded.Content.ReadFromJsonAsync<ItemDto>())!.Photos.ShouldHaveSingleItem();

        var menu = (await api.CreateClient().GetFromJsonAsync<PublicMenuDto>($"/api/v1/public/sellers/{shop.Store.Slug}/menu"))!;
        menu.Sections.SelectMany(s => s.Items).Single(i => i.Id == shop.Calabresa).Photos.ShouldHaveSingleItem().ThumbUrl.ShouldBe(photo.ThumbUrl);

        var thumb = await api.CreateClient().GetAsync(photo.ThumbUrl);
        thumb.StatusCode.ShouldBe(HttpStatusCode.OK);
        thumb.Content.Headers.ContentType!.MediaType.ShouldBe("image/jpeg");
        (await api.CreateClient().GetAsync(photo.Url)).StatusCode.ShouldBe(HttpStatusCode.OK);

        (await owner.DeleteAsync($"/api/v1/seller/catalog/items/{shop.Calabresa}/photos/{photo.Id}")).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await api.CreateClient().GetAsync(photo.Url)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task RN_CAT_01_Arquivo_que_nao_e_imagem_e_recusado_e_limite_de_5_fotos()
    {
        var shop = await OrderingTests.Shop(api);
        var owner = shop.Store.Owner;
        var fake = await owner.PostAsync($"/api/v1/seller/catalog/items/{shop.Calabresa}/photos", Upload("isto não é imagem"u8.ToArray(), "x.png"));
        (await TestMarket.CodeOf(fake)).ShouldBe("catalog.photo_invalid");

        for (var i = 0; i < 5; i++)
        {
            (await owner.PostAsync($"/api/v1/seller/catalog/items/{shop.Calabresa}/photos", Upload(TinyPng(), "p.png"))).StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        (await TestMarket.CodeOf(await owner.PostAsync($"/api/v1/seller/catalog/items/{shop.Calabresa}/photos", Upload(TinyPng(), "p.png")))).ShouldBe("catalog.photos_limit");
    }

    [Fact]
    public async Task Foto_de_item_de_outra_loja_nao_e_aceita()
    {
        var mine = await OrderingTests.Shop(api);
        var other = await TestMarket.ApprovedStore(api);
        var response = await other.Owner.PostAsync($"/api/v1/seller/catalog/items/{mine.Calabresa}/photos", Upload(TinyPng(), "p.png"));
        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task SEL_Documento_da_licenca_so_para_dono_e_revisor_e_pdf_conferido_pelo_conteudo()
    {
        var store = await TestMarket.ApprovedStore(api);
        var added = await store.Owner.PostAsJsonAsync("/api/v1/seller/licenses", new { type = LicenseTypes.AnpGlpReseller, number = "ANP-0002", validUntil = DateOnly.FromDateTime(DateTime.UtcNow.AddYears(1)) });
        var license = (await added.Content.ReadFromJsonAsync<LicenseDto>())!;
        license.HasDocument.ShouldBeFalse();

        var notPdf = await store.Owner.PostAsync($"/api/v1/seller/licenses/{license.Id}/document", Upload("GIF89a...."u8.ToArray(), "x.pdf", "application/pdf"));
        (await TestMarket.CodeOf(notPdf)).ShouldBe("sellers.document_invalid");

        var pdf = "%PDF-1.4\n%mawi\n"u8.ToArray();
        var sent = await store.Owner.PostAsync($"/api/v1/seller/licenses/{license.Id}/document", Upload(pdf, "alvara.pdf", "application/pdf"));
        sent.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await sent.Content.ReadFromJsonAsync<LicenseDto>())!.HasDocument.ShouldBeTrue();

        var own = await store.Owner.GetAsync($"/api/v1/seller/licenses/{license.Id}/document");
        own.StatusCode.ShouldBe(HttpStatusCode.OK);
        own.Content.Headers.ContentType!.MediaType.ShouldBe("application/pdf");
        own.Headers.CacheControl!.NoStore.ShouldBeTrue();

        var (attendant, _) = await TestMarket.Member(api, store, "attendant");
        (await attendant.GetAsync($"/api/v1/seller/licenses/{license.Id}/document")).StatusCode.ShouldBe(HttpStatusCode.Forbidden);

        var reviewer = TestMarket.WithPermissions(api, SellersPermissions.Review);
        (await reviewer.GetAsync($"/api/v1/admin/sellers/{store.SellerId}/licenses/{license.Id}/document")).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await TestMarket.WithPermissions(api).GetAsync($"/api/v1/admin/sellers/{store.SellerId}/licenses/{license.Id}/document")).StatusCode.ShouldBe(HttpStatusCode.Forbidden);

        var other = await TestMarket.ApprovedStore(api);
        (await other.Owner.GetAsync($"/api/v1/seller/licenses/{license.Id}/document")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }
}
