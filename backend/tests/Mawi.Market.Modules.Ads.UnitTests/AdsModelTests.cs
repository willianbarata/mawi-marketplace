using Mawi.Market.Modules.Ads.Domain;
using Shouldly;

namespace Mawi.Market.Modules.Ads.UnitTests;

public sealed class AdsModelTests
{
    private static readonly DateTimeOffset Now = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Pedido_de_destaque_exige_anuncio_e_ativa_pelo_prazo_do_pacote()
    {
        var missing = AdOrder.Create(Guid.NewGuid(), null, AdPackageCodes.CategoryHighlight, 2_990, 7, Now);
        missing.IsFailure.ShouldBeTrue();
        missing.Error.ShouldBe(AdsErrors.ListingRequired);

        var order = AdOrder.Create(Guid.NewGuid(), Guid.NewGuid(), AdPackageCodes.CategoryHighlight, 2_990, 7, Now).Value;
        order.Status.ShouldBe(AdOrderStatus.PendingPayment);
        order.IsActiveAt(Now).ShouldBeFalse();

        order.Activate(Now).IsSuccess.ShouldBeTrue();
        order.Status.ShouldBe(AdOrderStatus.Active);
        order.EndsAt.ShouldBe(Now.AddDays(7));
        order.IsActiveAt(Now.AddDays(6)).ShouldBeTrue();
        order.IsActiveAt(Now.AddDays(8)).ShouldBeFalse();
    }

    [Fact]
    public void Moderacao_cancela_destaque_sem_reembolso_e_erro_de_sistema_estorna_RN_CLS_13()
    {
        var modOrder = AdOrder.Create(Guid.NewGuid(), Guid.NewGuid(), AdPackageCodes.HomeShowcase, 4_990, 3, Now).Value;
        modOrder.Activate(Now).IsSuccess.ShouldBeTrue();

        modOrder.CancelByModeration("Item proibido", Now.AddHours(2)).IsSuccess.ShouldBeTrue();
        modOrder.Status.ShouldBe(AdOrderStatus.CancelledByModeration);
        modOrder.RefundedAt.ShouldBeNull();
        modOrder.IsActiveAt(Now.AddHours(3)).ShouldBeFalse();

        var errOrder = AdOrder.Create(Guid.NewGuid(), Guid.NewGuid(), AdPackageCodes.CategoryHighlight, 2_990, 7, Now).Value;
        errOrder.Activate(Now).IsSuccess.ShouldBeTrue();
        errOrder.RefundSystemError("curto", Now.AddHours(1)).IsFailure.ShouldBeFalse();
        // Motivo muito curto (< 5 chars) falha:
        var shortErr = AdOrder.Create(Guid.NewGuid(), Guid.NewGuid(), AdPackageCodes.CategoryHighlight, 2_990, 7, Now).Value;
        shortErr.Activate(Now);
        shortErr.RefundSystemError("abc", Now.AddHours(1)).IsFailure.ShouldBeTrue();

        errOrder.Status.ShouldBe(AdOrderStatus.RefundedSystemError);
        errOrder.RefundedAt.ShouldNotBeNull();
    }

    [Fact]
    public void Assinatura_profissional_estende_validade_cumulativamente_R7()
    {
        var accId = Guid.NewGuid();
        var sub = ProfessionalSubscription.Create(accId, Guid.NewGuid(), 30, 50, 200, Now);
        sub.EndsAt.ShouldBe(Now.AddDays(30));
        sub.IsActiveAt(Now.AddDays(10)).ShouldBeTrue();

        // Renovar no dia 10 soma +30 dias a partir do vencimento atual
        sub.Extend(Guid.NewGuid(), 30, 50, 200, Now.AddDays(10));
        sub.EndsAt.ShouldBe(Now.AddDays(60));
    }

    [Fact]
    public void Ranking_de_boost_prioriza_vitrine_sobre_destaque_de_categoria()
    {
        AdPackageCodes.BoostRankFor(AdPackageCodes.HomeShowcase).ShouldBeGreaterThan(AdPackageCodes.BoostRankFor(AdPackageCodes.CategoryHighlight));
        AdPackageCodes.BoostRankFor(AdPackageCodes.CategoryHighlight).ShouldBeGreaterThan(AdPackageCodes.BoostRankFor(AdPackageCodes.Bump));
    }
}
