using Mawi.Market.Modules.Taxonomy.Domain;
using Shouldly;

namespace Mawi.Market.Modules.Taxonomy.UnitTests;

/// <summary>Regras de categoria (SPEC-TAX-001) sem banco.</summary>
public sealed class CategoryRulesTests
{
    private static readonly string[] Licenses = ["anp_glp_reseller", "sanitary_license"];

    private static Category Root(string name, CategoryRules rules) =>
        Category.Create(Verticals.Delivery, null, name, null, null, 0, rules, Licenses).Value;

    [Fact]
    public void CA_TAX_01_Subcategoria_herda_licenca_exigida()
    {
        var gas = Root("Gás de cozinha", new CategoryRules(["anp_glp_reseller"], null, false, null));

        var p13 = Category.Create(Verticals.Delivery, gas, "Botijão P13", null, null, 0, CategoryRules.None, Licenses).Value;

        p13.Rules.RequiredLicenses.ShouldBe(["anp_glp_reseller"]);
        p13.Path.ShouldBe($"{gas.Id}/{p13.Id}");
        p13.Depth.ShouldBe(2);
    }

    [Fact]
    public void CA_TAX_02_Subcategoria_nao_pode_afrouxar_idade_minima()
    {
        var drinks = Root("Bebidas", new CategoryRules([], 18, false, null));
        var beer = Category.Create(Verticals.Delivery, drinks, "Cerveja", null, null, 0, CategoryRules.None, Licenses).Value;
        beer.Rules.MinimumAge.ShouldBe(18);

        var removed = beer.SetRules(CategoryRules.None, drinks.Rules, Licenses);
        removed.IsFailure.ShouldBeTrue();
        removed.Error.Code.ShouldBe("taxonomy.rule_cannot_relax");

        beer.SetRules(new CategoryRules([], 16, false, null), drinks.Rules, Licenses).Error.Code.ShouldBe("taxonomy.rule_cannot_relax");
        beer.SetRules(new CategoryRules([], 21, false, null), drinks.Rules, Licenses).IsSuccess.ShouldBeTrue();
        beer.Rules.MinimumAge.ShouldBe(21);
    }

    [Fact]
    public void RN_TAX_02_Janela_de_venda_so_pode_estreitar_e_proibida_nao_volta()
    {
        var parent = new CategoryRules([], null, true, new SaleWindow(new TimeOnly(8, 0), new TimeOnly(23, 0)));
        var wider = new CategoryRules([], null, true, new SaleWindow(new TimeOnly(6, 0), new TimeOnly(23, 0)));
        var narrower = new CategoryRules([], null, true, new SaleWindow(new TimeOnly(10, 0), new TimeOnly(22, 0)));
        var allowed = narrower with { Prohibited = false };

        parent.IsRelaxedBy(wider).ShouldBeTrue();
        parent.IsRelaxedBy(narrower).ShouldBeFalse();
        parent.IsRelaxedBy(allowed).ShouldBeTrue();
        var merged = parent.Merge(CategoryRules.None);
        merged.Prohibited.ShouldBeTrue();
        merged.SaleWindow.ShouldBe(parent.SaleWindow);
    }

    [Fact]
    public void RN_TAX_01_Arvore_tem_no_maximo_tres_niveis()
    {
        var level1 = Root("Restaurantes", CategoryRules.None);
        var level2 = Category.Create(Verticals.Delivery, level1, "Pizza", null, null, 0, CategoryRules.None, Licenses).Value;
        var level3 = Category.Create(Verticals.Delivery, level2, "Pizza doce", null, null, 0, CategoryRules.None, Licenses).Value;

        Category.Create(Verticals.Delivery, level3, "Nível 4", null, null, 0, CategoryRules.None, Licenses).Error.Code.ShouldBe("taxonomy.too_deep");
        level3.Slug.ShouldBe("pizza-doce");
        level1.MoveTo(level2, 0, 3).Error.Code.ShouldBe("taxonomy.parent_invalid");
    }

    [Fact]
    public void RN_TAX_03_Atributo_lista_precisa_de_opcoes_e_chave_unica()
    {
        var water = Root("Água mineral", CategoryRules.None);

        water.SetAttributes([new CategoryAttribute("volume", "Volume", AttributeTypes.List, [], true)], new HashSet<string>()).IsFailure.ShouldBeTrue();
        water.SetAttributes(
            [new CategoryAttribute("volume", "Volume", AttributeTypes.List, ["20 L"], true), new CategoryAttribute("volume", "Outro", AttributeTypes.Text, [], false)],
            new HashSet<string>()).IsFailure.ShouldBeTrue();
        water.SetAttributes([new CategoryAttribute("volume", "Volume", AttributeTypes.List, ["20 L"], true)], new HashSet<string> { "volume" }).IsFailure.ShouldBeTrue();
        water.SetAttributes([new CategoryAttribute("volume", " Volume ", AttributeTypes.List, ["20 L"], true)], new HashSet<string>()).IsSuccess.ShouldBeTrue();
        water.OwnAttributes.Single().Label.ShouldBe("Volume");
    }
}
