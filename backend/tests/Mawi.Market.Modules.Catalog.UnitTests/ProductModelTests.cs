using Mawi.Market.Modules.Catalog.Domain;
using Shouldly;

namespace Mawi.Market.Modules.Catalog.UnitTests;

/// <summary>Regras de domínio do catálogo de varejo (SPEC-CAT-002).</summary>
public sealed class ProductModelTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 15, 15, 0, 0, TimeSpan.Zero);

    private static VariantDraft SampleVariant(
        string sku = "CAM-P-PRT",
        string name = "Preta P",
        long priceCents = 8990,
        long? promoCents = null,
        DateTimeOffset? promoStart = null,
        DateTimeOffset? promoEnd = null,
        int stock = 10,
        string? barcode = "7891234567890") =>
        new(null, sku, name, new Dictionary<string, string> { ["cor"] = "Preta", ["tamanho"] = "P" }, barcode, priceCents, promoCents, promoStart, promoEnd, stock);

    [Fact]
    public void RN_CAT2_01_Cria_produto_valido_com_variacoes_e_gera_slug()
    {
        var sellerId = Guid.CreateVersion7();
        var categoryId = Guid.CreateVersion7();
        var draft = new ProductDraft(categoryId, "Camiseta Algodão Premium", "100% algodão", "MAWI Basic", 250, 20, 4, 28, null, [SampleVariant(), SampleVariant("CAM-M-PRT", "Preta M")]);

        var result = Product.Create(sellerId, draft, Now);
        result.IsSuccess.ShouldBeTrue();
        var product = result.Value;
        product.Slug.ShouldStartWith("camiseta-algodao-premium-");
        product.Variants.Count.ShouldBe(2);
        product.Variants[0].NormalizedSku.ShouldBe("CAM-P-PRT");
        product.Variants[0].AvailableStock.ShouldBe(10);
    }

    [Fact]
    public void RN_CAT2_02_Recusa_sku_duplicado_no_mesmo_produto_e_ean_invalido()
    {
        var sellerId = Guid.CreateVersion7();
        var categoryId = Guid.CreateVersion7();

        var dup = Product.Create(sellerId, new ProductDraft(categoryId, "Camiseta", null, null, 200, 10, 5, 10, null, [SampleVariant("abc-1"), SampleVariant("  ABC-1 ")]), Now);
        dup.IsFailure.ShouldBeTrue();
        dup.Error.ShouldBe(CatalogErrors.SkuDuplicate);

        var badEan = Product.Create(sellerId, new ProductDraft(categoryId, "Camiseta", null, null, 200, 10, 5, 10, null, [SampleVariant(barcode: "12345")]), Now);
        badEan.IsFailure.ShouldBeTrue();
        badEan.Error.ShouldBe(CatalogErrors.InvalidVariant);

        var badDims = Product.Create(sellerId, new ProductDraft(categoryId, "Camiseta", null, null, 0, 10, 5, 10, null, [SampleVariant()]), Now);
        badDims.IsFailure.ShouldBeTrue();
        badDims.Error.ShouldBe(CatalogErrors.InvalidProduct);
    }

    [Fact]
    public void RN_CAT2_04_RN_MKT_02_Promocao_valida_historico_30_dias_e_calcula_preco_efetivo()
    {
        // Subiu preço de R$ 100 para R$ 150 para fingir promoção a R$ 110 → recusado.
        var fakePromo = ProductVariant.ValidatePromo(
            regularPriceCents: 15000,
            promoPriceCents: 11000,
            promoStartsAt: Now.AddHours(-1),
            promoEndsAt: Now.AddDays(5),
            minRegularPriceLast30Days: 10000,
            now: Now);
        fakePromo.IsFailure.ShouldBeTrue();
        fakePromo.Error.ShouldBe(CatalogErrors.PromoPriceInvalid);

        // Promoção real mantendo preço "de" R$ 100 por R$ 85 → aceita e vigente.
        var valid = ProductVariant.Create(
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            SampleVariant(priceCents: 10000, promoCents: 8500, promoStart: Now.AddHours(-1), promoEnd: Now.AddDays(2)),
            Now,
            minRegularPriceLast30Days: 10000);
        valid.IsSuccess.ShouldBeTrue();

        var (effectiveDuring, compareDuring) = valid.Value.EffectivePriceAt(Now);
        effectiveDuring.ShouldBe(8500);
        compareDuring.ShouldBe(10000);

        var (effectiveAfter, compareAfter) = valid.Value.EffectivePriceAt(Now.AddDays(3));
        effectiveAfter.ShouldBe(10000);
        compareAfter.ShouldBeNull();
    }
}
