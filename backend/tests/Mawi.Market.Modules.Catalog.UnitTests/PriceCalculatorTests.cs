using Mawi.Market.Modules.Catalog.Domain;
using Shouldly;

namespace Mawi.Market.Modules.Catalog.UnitTests;

/// <summary>Preço da linha e disponibilidade (SPEC-CAT-001) sem banco.</summary>
public sealed class PriceCalculatorTests
{
    private static readonly Guid Seller = Guid.CreateVersion7();
    private static readonly Guid Section = Guid.CreateVersion7();
    private static readonly Guid Category = Guid.CreateVersion7();

    private static Item Pizza(string name, long medium, long large, params Guid[] groups) =>
        Item.Create(Seller, new ItemDraft(Section, Category, name, null, 0,
            [new ItemSize(Guid.Empty, "Média", medium), new ItemSize(Guid.Empty, "Grande", large)],
            groups, new Dictionary<string, string>(), null, null, AllowsHalfAndHalf: true), 0).Value.Published();

    private static OptionGroup Crust() => OptionGroup.Create(Seller, "Escolha a borda", 0, 1,
    [
        new OptionChoice(Guid.Empty, "Catupiry", 800, new Dictionary<string, long> { ["Grande"] = 1000 }, true),
        new OptionChoice(Guid.Empty, "Cheddar", 800, null, true),
    ]).Value;

    private static Guid Size(Item item, string name) => item.Sizes.Single(s => s.Name == name).Id;

    [Fact]
    public void CA_CAT_01_Duas_bordas_num_grupo_de_maximo_1_sao_recusadas()
    {
        var crust = Crust();
        var pizza = Pizza("Calabresa", 4990, 5990, crust.Id);
        var groups = new Dictionary<Guid, OptionGroup> { [crust.Id] = crust };

        var two = PriceCalculator.UnitPrice(pizza, null, new LineChoice(Size(pizza, "Grande"), [crust.Options[0].Id, crust.Options[1].Id]), groups, _ => true);
        two.IsFailure.ShouldBeTrue();
        two.Error.Code.ShouldBe("catalog.options_out_of_range");

        // Uma borda: preço por tamanho (RN-CAT-03).
        PriceCalculator.UnitPrice(pizza, null, new LineChoice(Size(pizza, "Grande"), [crust.Options[0].Id]), groups, _ => true).Value.ShouldBe(5990 + 1000);
        PriceCalculator.UnitPrice(pizza, null, new LineChoice(Size(pizza, "Média"), [crust.Options[0].Id]), groups, _ => true).Value.ShouldBe(4990 + 800);
    }

    [Fact]
    public void CA_CAT_06_Meio_a_meio_cobra_o_maior_preco()
    {
        var calabresa = Pizza("Calabresa", 4990, 5990);
        var quatroQueijos = Pizza("Quatro queijos", 5290, 6290);

        var price = PriceCalculator.UnitPrice(calabresa, quatroQueijos, new LineChoice(Size(calabresa, "Grande"), []), new Dictionary<Guid, OptionGroup>(), _ => true);

        price.Value.ShouldBe(6290);
    }

    [Fact]
    public void RN_CAT_02_Grupo_obrigatorio_e_opcao_de_fora_sao_recusados()
    {
        var sauce = OptionGroup.Create(Seller, "Molho", 1, 2, [new OptionChoice(Guid.Empty, "Barbecue", 0, null, true)]).Value;
        var burger = Item.Create(Seller, new ItemDraft(Section, Category, "X-Burger", null, 2500, [], [sauce.Id], new Dictionary<string, string>(), null, null, false), 0).Value.Published();
        var groups = new Dictionary<Guid, OptionGroup> { [sauce.Id] = sauce };

        PriceCalculator.UnitPrice(burger, null, new LineChoice(null, []), groups, _ => true).Error.Code.ShouldBe("catalog.options_out_of_range");
        PriceCalculator.UnitPrice(burger, null, new LineChoice(null, [Guid.CreateVersion7()]), groups, _ => true).Error.Code.ShouldBe("catalog.options_out_of_range");
        PriceCalculator.UnitPrice(burger, null, new LineChoice(null, [sauce.Options[0].Id]), groups, _ => true).Value.ShouldBe(2500);
    }

    [Fact]
    public void CA_CAT_02_Item_esgotado_nao_entra_no_carrinho()
    {
        var pizza = Pizza("Calabresa", 4990, 5990);
        pizza.SetSoldOut(true).IsSuccess.ShouldBeTrue();

        pizza.IsAvailableAt(new TimeOnly(20, 0), storeOpen: true).ShouldBeFalse();
        PriceCalculator.UnitPrice(pizza, null, new LineChoice(Size(pizza, "Grande"), []), new Dictionary<Guid, OptionGroup>(), i => i.IsAvailableAt(new TimeOnly(20, 0), true))
            .Error.Code.ShouldBe("catalog.item_unavailable");
    }

    [Fact]
    public void CA_CAT_03_Item_ate_11h_nao_esta_disponivel_as_11h01()
    {
        var breakfast = Item.Create(Seller, new ItemDraft(Section, Category, "Café da manhã", null, 1800, [], [], new Dictionary<string, string>(), new TimeOnly(6, 0), new TimeOnly(11, 0), false), 0).Value.Published();

        breakfast.IsAvailableAt(new TimeOnly(11, 0, 59), storeOpen: true).ShouldBeTrue();
        breakfast.IsAvailableAt(new TimeOnly(11, 1), storeOpen: true).ShouldBeFalse();
        breakfast.IsAvailableAt(new TimeOnly(10, 0), storeOpen: false).ShouldBeFalse();
    }

    [Fact]
    public void RN_CAT_09_Meio_a_meio_so_entre_sabores_que_aceitam_e_com_o_mesmo_tamanho()
    {
        var pizza = Pizza("Calabresa", 4990, 5990);
        var other = Item.Create(Seller, new ItemDraft(Section, Category, "Brotinho", null, 0, [new ItemSize(Guid.Empty, "Broto", 2990)], [], new Dictionary<string, string>(), null, null, true), 0).Value.Published();

        PriceCalculator.UnitPrice(pizza, other, new LineChoice(Size(pizza, "Grande"), []), new Dictionary<Guid, OptionGroup>(), _ => true).Error.Code.ShouldBe("catalog.flavors_invalid");
    }
}

internal static class ItemTestExtensions
{
    public static Item Published(this Item item)
    {
        item.Publish();
        return item;
    }
}
