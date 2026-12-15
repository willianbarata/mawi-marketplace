using Mawi.Market.Modules.Template.Domain;
using Shouldly;

namespace Mawi.Market.Modules.Template.UnitTests;

public sealed class TemplateItemTests
{
    private static readonly Guid Seller = Guid.CreateVersion7();

    [Fact]
    public void Cria_item_do_vendedor_com_preco_em_centavos_e_evento()
    {
        var item = TemplateItem.Create(Seller, "  Pizza calabresa ", 4990).Value;

        item.SellerId.ShouldBe(Seller);
        item.Name.ShouldBe("Pizza calabresa");
        item.PriceCents.ShouldBe(4990);
        item.DomainEvents.ShouldHaveSingleItem().ShouldBeOfType<TemplateItemCreated>();
    }

    [Theory]
    [InlineData("", 100)]
    [InlineData("Item", -1)]
    public void Recusa_nome_vazio_e_preco_negativo(string name, long price) =>
        TemplateItem.Create(Seller, name, price).IsFailure.ShouldBeTrue();

    [Fact]
    public void Vendedor_vazio_e_erro_de_programacao() =>
        Should.Throw<ArgumentException>(() => TemplateItem.Create(Guid.Empty, "Item", 100));
}
