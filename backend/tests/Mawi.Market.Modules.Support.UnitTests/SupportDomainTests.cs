using Mawi.Market.Modules.Support.Domain;
using Shouldly;

namespace Mawi.Market.Modules.Support.UnitTests;

public sealed class SupportDomainTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 15, 15, 0, 0, TimeSpan.Zero);

    [Fact]
    public void RN_SUP_01_Disputa_congela_e_RN_SUP_02_Prazo_48h_resolve_a_favor_do_consumidor()
    {
        var opened = SupportTicket.Open(
            Guid.CreateVersion7(),
            "Pizzaria Forno",
            Guid.CreateVersion7(),
            42,
            Guid.CreateVersion7(),
            "Ana Silva",
            "pix",
            10_000,
            SupportReasons.ItemMissing,
            "Faltou o refrigerante do pedido",
            disputedCents: 3_000,
            deliveredAt: Now.AddHours(-1),
            openWindowDays: 7,
            firstResponseSlaHours: 4,
            sellerReplySlaHours: 48,
            now: Now);

        opened.IsSuccess.ShouldBeTrue();
        var ticket = opened.Value;
        ticket.CustomerFirstName.ShouldBe("Ana");
        ticket.DisputeFrozen.ShouldBeTrue();
        ticket.FirstResponseDueAt.ShouldBe(Now.AddHours(4));
        ticket.SellerReplyDueAt.ShouldBe(Now.AddHours(48));
        ticket.IsSlaBreached(Now.AddHours(3)).ShouldBeFalse();
        ticket.IsSlaBreached(Now.AddHours(5)).ShouldBeTrue();
        ticket.IsSellerDeadlineExpired(Now.AddHours(47)).ShouldBeFalse();
        ticket.IsSellerDeadlineExpired(Now.AddHours(48)).ShouldBeTrue();

        // Resolver libera o congelamento de disputa (RN-SUP-01).
        var resolved = ticket.Resolve(TicketResolution.SlaAutoFavorCustomer, "Sem resposta em 48h", null, Now.AddHours(49));
        resolved.IsSuccess.ShouldBeTrue();
        ticket.DisputeFrozen.ShouldBeFalse();
        ticket.Status.ShouldBe(TicketStatus.Resolved);
        ticket.IsActive.ShouldBeFalse();

        // Mensagem após resolvido é bloqueada.
        var after = ticket.AddMessage(Guid.CreateVersion7(), "customer", "Ana", "Ainda esperando", false, Now.AddHours(50));
        after.IsFailure.ShouldBeTrue();
        after.Error.Code.ShouldBe(SupportErrors.TicketClosed.Code);
    }

    [Fact]
    public void RN_SUP_03_Janela_pos_entrega_de_7_dias_e_RN_SUP_06_validacao_de_reembolso()
    {
        var expiredWindow = SupportTicket.Open(
            Guid.CreateVersion7(),
            "Pizzaria Forno",
            Guid.CreateVersion7(),
            43,
            Guid.CreateVersion7(),
            "Ana Silva",
            "pix",
            10_000,
            SupportReasons.QualityIssue,
            "Pizza chegou fria demais",
            disputedCents: 0,
            deliveredAt: Now.AddDays(-8),
            openWindowDays: 7,
            firstResponseSlaHours: 4,
            sellerReplySlaHours: 48,
            now: Now);
        expiredWindow.IsFailure.ShouldBeTrue();
        expiredWindow.Error.Code.ShouldBe(SupportErrors.WindowClosed.Code);

        var ok = SupportTicket.Open(
            Guid.CreateVersion7(),
            "Pizzaria Forno",
            Guid.CreateVersion7(),
            44,
            Guid.CreateVersion7(),
            "Ana Silva",
            "pix",
            10_000,
            SupportReasons.WrongItem,
            "Veio outro sabor no lugar da calabresa",
            disputedCents: 3_000,
            deliveredAt: Now.AddDays(-2),
            openWindowDays: 7,
            firstResponseSlaHours: 4,
            sellerReplySlaHours: 48,
            now: Now).Value;

        ok.ValidateRefund(0, "Motivo valido").IsFailure.ShouldBeTrue();
        ok.ValidateRefund(15_000, "Motivo valido").Error.Code.ShouldBe(SupportErrors.InvalidRefundAmount.Code);
        ok.ValidateRefund(3_000, "abc").Error.Code.ShouldBe(SupportErrors.RefundReasonRequired.Code);
        ok.ValidateRefund(3_000, "Item trocado confirmado").IsSuccess.ShouldBeTrue();
    }
}
