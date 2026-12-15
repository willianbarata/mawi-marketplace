using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Mawi.Market.Modules.Catalog.Application;
using Mawi.Market.Modules.Catalog.Contracts;
using Mawi.Market.Modules.Catalog.Infrastructure.Persistence;
using Mawi.Market.Modules.Ordering.Application;
using Mawi.Market.Modules.Taxonomy.Application;
using Mawi.Market.Modules.Taxonomy.Contracts;
using MiniExcelLibs;
using Shouldly;

namespace Mawi.Market.Api.IntegrationTests;

/// <summary>SPEC-CAT-002 — catálogo de varejo: variações/SKU, estoque com reserva atômica, promoção 30d e importação CSV/XLSX.</summary>
[Collection(ApiCollection.Name)]
public sealed class RetailCatalogTests(ApiFactory api)
{
    private async Task<Guid> StoreCategoryId(string name = "Roupas") =>
        (await api.CreateClient().GetFromJsonAsync<List<CategoryNodeDto>>("/api/v1/public/categories?vertical=stores"))!
            .SelectMany(n => n.Children.Prepend(n))
            .First(n => n.Name == name)
            .Id;

    private static object VariantPayload(
        string sku,
        string name = "Preta P",
        long priceCents = 8990,
        int stockOnHand = 5,
        Guid? id = null,
        long? promoPriceCents = null,
        DateTimeOffset? promoStartsAt = null,
        DateTimeOffset? promoEndsAt = null,
        string? barcode = "7891234567890") => new
    {
        id,
        sku,
        name,
        options = new Dictionary<string, string> { ["cor"] = "Preta" },
        barcode,
        priceCents,
        promoPriceCents,
        promoStartsAt,
        promoEndsAt,
        stockOnHand,
        active = true,
    };

    private static object ProductPayload(Guid categoryId, string name, params object[] variants) => new
    {
        categoryId,
        name,
        description = "Produto de teste de varejo",
        brand = "Marca Local",
        weightGrams = 300,
        widthCm = 20,
        heightCm = 5,
        lengthCm = 25,
        attributes = new Dictionary<string, string>(),
        variants,
    };

    private static MultipartFormDataContent SpreadsheetUpload(byte[] bytes, string fileName, string contentType)
    {
        var content = new ByteArrayContent(bytes);
        content.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        return new MultipartFormDataContent { { content, "file", fileName } };
    }

    [Fact]
    public async Task CA_CAT2_01_Crud_de_produto_com_variacoes_foto_publicacao_e_sku_unico()
    {
        var store = await TestMarket.ApprovedStore(api);
        var categoryId = await StoreCategoryId("Roupas");

        var createdResp = await store.Owner.PostAsJsonAsync(
            "/api/v1/seller/catalog/products",
            ProductPayload(categoryId, "Camiseta Algodão", VariantPayload("CAM-P-01", "Preta P", 7990, 8), VariantPayload("CAM-M-01", "Preta M", 7990, 4)));
        createdResp.StatusCode.ShouldBe(HttpStatusCode.Created, await createdResp.Content.ReadAsStringAsync());
        var product = (await createdResp.Content.ReadFromJsonAsync<ProductDto>())!;
        product.Variants.Count.ShouldBe(2);
        product.Status.ShouldBe("draft");

        // Foto do produto.
        var photoResp = await store.Owner.PostAsync($"/api/v1/seller/catalog/products/{product.Id}/photos", FilesTests.Upload(FilesTests.TinyPng(), "camiseta.png"));
        photoResp.StatusCode.ShouldBe(HttpStatusCode.OK);
        var withPhoto = (await photoResp.Content.ReadFromJsonAsync<ProductDto>())!;
        withPhoto.Photos.ShouldHaveSingleItem();

        // Publica e confere na vitrine pública.
        (await store.Owner.PostAsync($"/api/v1/seller/catalog/products/{product.Id}/publish", null)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        var pub = (await api.CreateClient().GetFromJsonAsync<PublicProductsDto>($"/api/v1/public/sellers/{store.Slug}/products"))!;
        var listed = pub.Products.ShouldHaveSingleItem();
        listed.Id.ShouldBe(product.Id);
        listed.Available.ShouldBeTrue();
        listed.Variants.Count.ShouldBe(2);
        listed.Variants.Single(v => v.Sku == "CAM-P-01").AvailableStock.ShouldBe(8);

        // SKU duplicado na mesma loja (case-insensitive) é recusado com 409.
        var dupResp = await store.Owner.PostAsJsonAsync(
            "/api/v1/seller/catalog/products",
            ProductPayload(categoryId, "Outra Camiseta", VariantPayload("cam-p-01", "Branca P", 6990, 2)));
        dupResp.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await TestMarket.CodeOf(dupResp)).ShouldBe("catalog.sku_duplicate");
    }

    [Fact]
    public async Task CA_CAT2_02_Variacao_sem_estoque_fica_esgotada_com_avise_me()
    {
        var store = await TestMarket.ApprovedStore(api);
        var categoryId = await StoreCategoryId("Calçados");

        var product = (await (await store.Owner.PostAsJsonAsync(
            "/api/v1/seller/catalog/products",
            ProductPayload(categoryId, "Tênis Urbano", VariantPayload("TEN-40", "Preto 40", 19990, stockOnHand: 0)))).Content.ReadFromJsonAsync<ProductDto>())!;
        var variantId = product.Variants.Single().Id;
        (await store.Owner.PostAsync($"/api/v1/seller/catalog/products/{product.Id}/publish", null)).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        // Visível como esgotado (RN-MKT-01).
        var pub = (await api.CreateClient().GetFromJsonAsync<PublicProductsDto>($"/api/v1/public/sellers/{store.Slug}/products"))!;
        var listed = pub.Products.ShouldHaveSingleItem();
        listed.SoldOut.ShouldBeTrue();
        listed.Available.ShouldBeFalse();
        listed.Variants.Single().SoldOut.ShouldBeTrue();

        // Nunca vendável no carrinho.
        var consumer = await TestMarket.Consumer(api);
        var addResp = await consumer.PutAsJsonAsync("/api/v1/me/cart/lines", new { itemId = product.Id, variantId, quantity = 1, optionIds = Array.Empty<Guid>() });
        addResp.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await TestMarket.CodeOf(addResp)).ShouldBe("catalog.out_of_stock");

        // "Avise-me" (idempotente) + reposição dispara evento no Outbox.
        (await consumer.PostAsJsonAsync("/api/v1/me/stock-alerts", new { productId = product.Id, variantId })).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await consumer.PostAsJsonAsync("/api/v1/me/stock-alerts", new { productId = product.Id, variantId })).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        var replenish = await store.Owner.PatchAsJsonAsync($"/api/v1/seller/catalog/products/{product.Id}/variants/{variantId}/stock", new { stockOnHand = 5 });
        replenish.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await replenish.Content.ReadFromJsonAsync<ProductVariantDto>())!.AvailableStock.ShouldBe(5);

        await using var scope = api.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();
        var alerts = await db.StockAlerts.IgnoreQueryFilters().Where(a => a.VariantId == variantId).ToListAsync();
        alerts.ShouldHaveSingleItem().NotifiedAt.ShouldNotBeNull();
        var outbox = await db.OutboxMessages.Where(m => m.Type.Contains(nameof(ProductBackInStockIntegrationEvent))).ToListAsync();
        outbox.ShouldContain(m => m.Payload.Contains(variantId.ToString()));
    }

    [Fact]
    public async Task CA_CAT2_03_Promocao_valida_historico_de_30_dias_e_aplica_preco_no_checkout()
    {
        var store = await TestMarket.ApprovedStore(api);
        var categoryId = await StoreCategoryId("Utilidades domésticas");

        var product = (await (await store.Owner.PostAsJsonAsync(
            "/api/v1/seller/catalog/products",
            ProductPayload(categoryId, "Panela Inox", VariantPayload("PAN-01", "20 cm", priceCents: 10000, stockOnHand: 5)))).Content.ReadFromJsonAsync<ProductDto>())!;
        var variantId = product.Variants.Single().Id;
        (await store.Owner.PostAsync($"/api/v1/seller/catalog/products/{product.Id}/publish", null)).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        // RN-MKT-02: subir o preço regular para R$ 150 e fingir promoção por R$ 110 é bloqueado.
        var now = DateTimeOffset.UtcNow;
        var fakePromo = await store.Owner.PatchAsJsonAsync(
            $"/api/v1/seller/catalog/products/{product.Id}",
            ProductPayload(categoryId, "Panela Inox", VariantPayload("PAN-01", "20 cm", priceCents: 15000, stockOnHand: 5, id: variantId, promoPriceCents: 11000, promoStartsAt: now.AddHours(-1), promoEndsAt: now.AddDays(3))));
        fakePromo.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await TestMarket.CodeOf(fakePromo)).ShouldBe("catalog.promo_price_invalid");

        // Promoção real mantendo "de" R$ 100 por R$ 85 é aceita e cobrada no checkout.
        var realPromo = await store.Owner.PatchAsJsonAsync(
            $"/api/v1/seller/catalog/products/{product.Id}",
            ProductPayload(categoryId, "Panela Inox", VariantPayload("PAN-01", "20 cm", priceCents: 10000, stockOnHand: 5, id: variantId, promoPriceCents: 8500, promoStartsAt: now.AddHours(-1), promoEndsAt: now.AddDays(3))));
        realPromo.StatusCode.ShouldBe(HttpStatusCode.OK, await realPromo.Content.ReadAsStringAsync());
        var updated = (await realPromo.Content.ReadFromJsonAsync<ProductDto>())!;
        updated.Variants.Single().EffectivePriceCents.ShouldBe(8500);
        updated.Variants.Single().CompareAtPriceCents.ShouldBe(10000);

        var consumer = await TestMarket.Consumer(api);
        var address = await TestMarket.Address(consumer);
        (await consumer.PutAsJsonAsync("/api/v1/me/cart/lines", new { itemId = product.Id, variantId, quantity = 1, optionIds = Array.Empty<Guid>() })).StatusCode.ShouldBe(HttpStatusCode.OK);
        var order = await OrderingTests.Place(consumer, address, "pix");
        // R$ 85,00 produto + R$ 6,00 entrega = R$ 91,00.
        order.TotalCents.ShouldBe(9100);
    }

    [Fact]
    public async Task CA_CAT2_04_Categoria_proibida_ou_sem_licenca_bloqueia_publicacao()
    {
        var store = await TestMarket.ApprovedStore(api);
        var admin = TestMarket.WithPermissions(api, TaxonomyPermissions.Manage);

        var prohibitedCat = (await (await admin.PostAsJsonAsync("/api/v1/admin/categories", new { vertical = "stores", name = $"Proibida-{Random.Shared.Next(10000)}", icon = "block" }))
            .Content.ReadFromJsonAsync<AdminCategoryRefDto>())!;
        (await admin.PutAsJsonAsync($"/api/v1/admin/categories/{prohibitedCat.Id}/rules", new { requiredLicenses = Array.Empty<string>(), prohibited = true })).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        var createProhibited = await store.Owner.PostAsJsonAsync(
            "/api/v1/seller/catalog/products",
            ProductPayload(prohibitedCat.Id, "Item Proibido", VariantPayload("PROIB-1")));
        createProhibited.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await TestMarket.CodeOf(createProhibited)).ShouldBe("catalog.category_prohibited");

        var regulatedCat = (await (await admin.PostAsJsonAsync("/api/v1/admin/categories", new { vertical = "stores", name = $"Regulada-{Random.Shared.Next(10000)}", icon = "verified" }))
            .Content.ReadFromJsonAsync<AdminCategoryRefDto>())!;
        (await admin.PutAsJsonAsync($"/api/v1/admin/categories/{regulatedCat.Id}/rules", new { requiredLicenses = new[] { "sanitary_license" }, prohibited = false })).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        var prod = (await (await store.Owner.PostAsJsonAsync(
            "/api/v1/seller/catalog/products",
            ProductPayload(regulatedCat.Id, "Item Regulado", VariantPayload("REG-1")))).Content.ReadFromJsonAsync<ProductDto>())!;
        var pubResp = await store.Owner.PostAsync($"/api/v1/seller/catalog/products/{prod.Id}/publish", null);
        pubResp.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await TestMarket.CodeOf(pubResp)).ShouldBe("sellers.license_required");
    }

    [Fact]
    public async Task CA_CAT2_05_Pedidos_simultaneos_nunca_deixam_estoque_negativo()
    {
        var store = await TestMarket.ApprovedStore(api);
        var categoryId = await StoreCategoryId("Eletrônicos e Informática");

        var product = (await (await store.Owner.PostAsJsonAsync(
            "/api/v1/seller/catalog/products",
            ProductPayload(categoryId, "Fone Bluetooth Edição Limitada", VariantPayload("FONE-01", "Preto", priceCents: 12000, stockOnHand: 3)))).Content.ReadFromJsonAsync<ProductDto>())!;
        var variantId = product.Variants.Single().Id;
        (await store.Owner.PostAsync($"/api/v1/seller/catalog/products/{product.Id}/publish", null)).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        // Prepara 10 compradores distintos com o mesmo produto no carrinho.
        var buyers = await Task.WhenAll(Enumerable.Range(0, 10).Select(async _ =>
        {
            var consumer = await TestMarket.Consumer(api);
            var address = await TestMarket.Address(consumer);
            (await consumer.PutAsJsonAsync("/api/v1/me/cart/lines", new { itemId = product.Id, variantId, quantity = 1, optionIds = Array.Empty<Guid>() })).StatusCode.ShouldBe(HttpStatusCode.OK);
            return (consumer, address);
        }));

        // Dispara os 10 checkouts simultaneamente.
        var responses = await Task.WhenAll(buyers.Select(async b =>
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/me/orders")
            {
                Content = JsonContent.Create(new { addressId = b.address, paymentMethod = "pix" }),
            };
            req.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
            return await b.consumer.SendAsync(req);
        }));

        var succeeded = responses.Where(r => r.StatusCode == HttpStatusCode.Created).ToList();
        var failed = responses.Where(r => r.StatusCode != HttpStatusCode.Created).ToList();

        succeeded.Count.ShouldBe(3);
        failed.Count.ShouldBe(7);
        foreach (var f in failed)
        {
            f.StatusCode.ShouldBe(HttpStatusCode.Conflict);
            (await TestMarket.CodeOf(f)).ShouldBe("catalog.out_of_stock");
        }

        // Confere saldo final no banco: disponível == 0, reservado == 3, físico == 3 (nunca negativo).
        var reloaded = (await store.Owner.GetFromJsonAsync<ProductDto>($"/api/v1/seller/catalog/products/{product.Id}"))!;
        var v = reloaded.Variants.Single();
        v.StockOnHand.ShouldBe(3);
        v.StockReserved.ShouldBe(3);
        v.AvailableStock.ShouldBe(0);
    }

    [Fact]
    public async Task CA_CAT2_06_Cancelamento_e_expiracao_liberam_estoque_de_forma_idempotente()
    {
        var store = await TestMarket.ApprovedStore(api);
        var categoryId = await StoreCategoryId("Papelaria e Brinquedos");

        var product = (await (await store.Owner.PostAsJsonAsync(
            "/api/v1/seller/catalog/products",
            ProductPayload(categoryId, "Mochila Escolar", VariantPayload("MOCH-01", "Azul", priceCents: 9990, stockOnHand: 5)))).Content.ReadFromJsonAsync<ProductDto>())!;
        var variantId = product.Variants.Single().Id;
        (await store.Owner.PostAsync($"/api/v1/seller/catalog/products/{product.Id}/publish", null)).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        var consumer = await TestMarket.Consumer(api);
        var address = await TestMarket.Address(consumer);
        (await consumer.PutAsJsonAsync("/api/v1/me/cart/lines", new { itemId = product.Id, variantId, quantity = 2, optionIds = Array.Empty<Guid>() })).StatusCode.ShouldBe(HttpStatusCode.OK);
        var order = await OrderingTests.Place(consumer, address, "pix");

        // Reservado: 5 físico, 2 reservado, 3 disponível.
        var mid = (await store.Owner.GetFromJsonAsync<ProductDto>($"/api/v1/seller/catalog/products/{product.Id}"))!.Variants.Single();
        mid.StockReserved.ShouldBe(2);
        mid.AvailableStock.ShouldBe(3);

        // Cancelamento libera a reserva imediatamente.
        (await consumer.PostAsJsonAsync($"/api/v1/me/orders/{order.Id}/cancel", new { reason = "Desisti" })).StatusCode.ShouldBe(HttpStatusCode.OK);
        var afterCancel = (await store.Owner.GetFromJsonAsync<ProductDto>($"/api/v1/seller/catalog/products/{product.Id}"))!.Variants.Single();
        afterCancel.StockOnHand.ShouldBe(5);
        afterCancel.StockReserved.ShouldBe(0);
        afterCancel.AvailableStock.ShouldBe(5);

        // Chamar ReleaseAsync de novo é idempotente (não soma estoque extra).
        await using (var scope = api.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<IInventoryService>().ReleaseAsync(order.Id, CancellationToken.None);
        }

        var afterRepeat = (await store.Owner.GetFromJsonAsync<ProductDto>($"/api/v1/seller/catalog/products/{product.Id}"))!.Variants.Single();
        afterRepeat.StockOnHand.ShouldBe(5);
        afterRepeat.AvailableStock.ShouldBe(5);
    }

    [Fact]
    public async Task CA_CAT2_07_Importacao_CSV_e_XLSX_gera_relatorio_de_erros_por_linha()
    {
        var store = await TestMarket.ApprovedStore(api);

        // Baixa modelos CSV e XLSX.
        var csvTpl = await store.Owner.GetAsync("/api/v1/seller/catalog/products/import/template?format=csv");
        csvTpl.StatusCode.ShouldBe(HttpStatusCode.OK);
        var xlsxTpl = await store.Owner.GetAsync("/api/v1/seller/catalog/products/import/template?format=xlsx");
        xlsxTpl.StatusCode.ShouldBe(HttpStatusCode.OK);

        // Importa CSV com 2 válidas + 3 inválidas (preço negativo, categoria inexistente, SKU repetido).
        var csv = string.Join("\r\n",
            "sku;nome;variacao;categoria;preco;estoque;cor;tamanho;ean;publicar",
            "IMP-01;Jaqueta Jeans;Azul M;Roupas;199,90;10;Azul;M;7891234567890;sim",
            "IMP-02;Cinto Couro;Preto U;Acessórios;59,90;7;Preto;U;;sim",
            "IMP-03;Erro Preço;U;Roupas;-10,00;5;;;;nao",
            "IMP-04;Erro Categoria;U;CategoriaQueNaoExiste;49,90;5;;;;nao",
            "IMP-01;Sku Repetido;U;Roupas;89,90;3;;;;nao");

        var csvResp = await store.Owner.PostAsync(
            "/api/v1/seller/catalog/products/import",
            SpreadsheetUpload(Encoding.UTF8.GetBytes(csv), "produtos.csv", "text/csv"));
        csvResp.StatusCode.ShouldBe(HttpStatusCode.OK, await csvResp.Content.ReadAsStringAsync());
        var csvReport = (await csvResp.Content.ReadFromJsonAsync<ImportProductsResultDto>())!;
        csvReport.TotalRows.ShouldBe(5);
        csvReport.Created.ShouldBe(2);
        csvReport.Updated.ShouldBe(0);
        csvReport.Failed.ShouldBe(3);
        csvReport.Errors.Select(e => e.LineNumber).ShouldBe([4, 5, 6]);

        // Importa XLSX atualizando IMP-01 e criando IMP-XLSX-01 + 1 linha com EAN inválido.
        var xlsxRows = new[]
        {
            new Dictionary<string, object?> { ["sku"] = "IMP-01", ["nome"] = "Jaqueta Jeans Atualizada", ["variacao"] = "Azul M", ["categoria"] = "Roupas", ["preco"] = "179,90", ["estoque"] = 12, ["ean"] = "", ["publicar"] = "sim" },
            new Dictionary<string, object?> { ["sku"] = "IMP-XLSX-01", ["nome"] = "Boné Esportivo", ["variacao"] = "Preto", ["categoria"] = "Esportes e Lazer", ["preco"] = "49,90", ["estoque"] = 20, ["ean"] = "", ["publicar"] = "sim" },
            new Dictionary<string, object?> { ["sku"] = "IMP-BAD-EAN", ["nome"] = "Erro EAN", ["variacao"] = "U", ["categoria"] = "Roupas", ["preco"] = "30,00", ["estoque"] = 2, ["ean"] = "123", ["publicar"] = "nao" },
        };
        using var ms = new MemoryStream();
        ms.SaveAs(xlsxRows);

        var xlsxResp = await store.Owner.PostAsync(
            "/api/v1/seller/catalog/products/import",
            SpreadsheetUpload(ms.ToArray(), "produtos.xlsx", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet"));
        xlsxResp.StatusCode.ShouldBe(HttpStatusCode.OK, await xlsxResp.Content.ReadAsStringAsync());
        var xlsxReport = (await xlsxResp.Content.ReadFromJsonAsync<ImportProductsResultDto>())!;
        xlsxReport.Created.ShouldBe(1);
        xlsxReport.Updated.ShouldBe(1);
        xlsxReport.Failed.ShouldBe(1);
        xlsxReport.Errors.ShouldHaveSingleItem().LineNumber.ShouldBe(4);

        var all = (await store.Owner.GetFromJsonAsync<List<ProductDto>>("/api/v1/seller/catalog/products"))!;
        all.Count.ShouldBe(3);
        all.Single(p => p.Variants.Any(v => v.Sku == "IMP-01")).Variants.Single().StockOnHand.ShouldBe(12);
    }

    [Fact]
    public async Task CA_CAT2_08_Permissoes_e_isolamento_de_produtos_e_estoque()
    {
        var storeA = await TestMarket.ApprovedStore(api);
        var storeB = await TestMarket.ApprovedStore(api);
        var categoryId = await StoreCategoryId("Pet Shop");

        var product = (await (await storeA.Owner.PostAsJsonAsync(
            "/api/v1/seller/catalog/products",
            ProductPayload(categoryId, "Ração 10kg", VariantPayload("PET-10KG", "10 kg", 14990, 6)))).Content.ReadFromJsonAsync<ProductDto>())!;
        var variantId = product.Variants.Single().Id;

        // Atendente não cria produto, mas pode ajustar estoque.
        var (attendant, _) = await TestMarket.Member(api, storeA, "attendant");
        (await attendant.PostAsJsonAsync("/api/v1/seller/catalog/products", ProductPayload(categoryId, "Bloqueado", VariantPayload("ATT-1"))))
            .StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await attendant.PatchAsJsonAsync($"/api/v1/seller/catalog/products/{product.Id}/variants/{variantId}/stock", new { stockOnHand = 9 }))
            .StatusCode.ShouldBe(HttpStatusCode.OK);

        // Loja B não enxerga nem altera produto/estoque da Loja A.
        (await storeB.Owner.GetAsync($"/api/v1/seller/catalog/products/{product.Id}")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await storeB.Owner.PatchAsJsonAsync($"/api/v1/seller/catalog/products/{product.Id}/variants/{variantId}/stock", new { stockOnHand = 0 }))
            .StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }
}
