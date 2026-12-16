using Mawi.Market.Modules.Chat.Domain;
using Shouldly;

namespace Mawi.Market.Modules.Chat.UnitTests;

public sealed class ChatModelTests
{
    private static readonly DateTimeOffset Now = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Nao_permite_abrir_conversa_no_proprio_anuncio()
    {
        var owner = Guid.NewGuid();
        var res = Conversation.Open(Guid.NewGuid(), "Bicicleta", "bicicleta-123456", owner, owner, Now);
        res.IsFailure.ShouldBeTrue();
        res.Error.ShouldBe(ChatErrors.CannotChatOwnListing);
    }

    [Fact]
    public void Apagar_conversa_oculta_apenas_para_quem_apagou_e_reaparece_com_nova_mensagem_RN_CLS_08()
    {
        var buyer = Guid.NewGuid();
        var seller = Guid.NewGuid();
        var conv = Conversation.Open(Guid.NewGuid(), "Notebook", "notebook-123456", buyer, seller, Now).Value;

        conv.DeleteFor(buyer, Now.AddMinutes(5));
        conv.IsVisibleFor(buyer).ShouldBeFalse();
        conv.IsVisibleFor(seller).ShouldBeTrue();

        conv.TouchMessage(seller, Now.AddMinutes(10));
        conv.IsVisibleFor(buyer).ShouldBeTrue();
    }

    [Fact]
    public void Apenas_quem_bloqueou_pode_desbloquear()
    {
        var buyer = Guid.NewGuid();
        var seller = Guid.NewGuid();
        var conv = Conversation.Open(Guid.NewGuid(), "Mesa", "mesa-123456", buyer, seller, Now).Value;

        conv.Block(buyer);
        conv.IsBlocked.ShouldBeTrue();
        conv.Unblock(seller).IsFailure.ShouldBeTrue();
        conv.Unblock(buyer).IsSuccess.ShouldBeTrue();
        conv.IsBlocked.ShouldBeFalse();
    }

    [Fact]
    public void Localizacao_no_chat_arredonda_para_3_casas_decimais_e_proposta_so_aceita_uma_vez()
    {
        var convId = Guid.NewGuid();
        var buyer = Guid.NewGuid();
        var loc = ChatMessage.CreateLocation(convId, buyer, "Praça Central", -22.315678, -49.065432, Now).Value;
        loc.ApproxLatitude.ShouldBe(-22.316);
        loc.ApproxLongitude.ShouldBe(-49.065);

        var offer = ChatMessage.CreateOffer(convId, buyer, 35_000, "Retiro hoje", Now).Value;
        offer.OfferStatus.ShouldBe(OfferStatus.Pending);
        offer.RespondOffer(accept: true).IsSuccess.ShouldBeTrue();
        offer.OfferStatus.ShouldBe(OfferStatus.Accepted);
        offer.RespondOffer(accept: false).IsFailure.ShouldBeTrue();
    }
}
