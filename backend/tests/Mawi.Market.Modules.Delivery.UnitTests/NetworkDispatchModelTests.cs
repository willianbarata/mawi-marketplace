using Mawi.Market.Modules.Delivery.Domain;
using Shouldly;

namespace Mawi.Market.Modules.Delivery.UnitTests;

public sealed class NetworkDispatchModelTests
{
    [Fact]
    public void DispatchScorer_prioriza_entregador_mais_proximo_e_com_melhor_nota_RN_LOG_02()
    {
        var near = DispatchScorer.Score(distanceToPickupKm: 0.5, ratingAverage: 4.9, acceptanceRate: 0.9, vehicleType: "motorcycle", requiresLargeVehicle: false);
        var far = DispatchScorer.Score(distanceToPickupKm: 6.0, ratingAverage: 4.9, acceptanceRate: 0.9, vehicleType: "motorcycle", requiresLargeVehicle: false);
        near.ShouldBeGreaterThan(far);

        var carForLarge = DispatchScorer.Score(1.0, 4.8, 0.8, "car", requiresLargeVehicle: true);
        var bikeForLarge = DispatchScorer.Score(1.0, 4.8, 0.8, "bike", requiresLargeVehicle: true);
        carForLarge.ShouldBeGreaterThan(bikeForLarge);
    }

    [Fact]
    public void CityNetworkTariff_calcula_split_padrao_80_20()
    {
        var (total, payout, margin) = CityNetworkTariff.CalculateDefault(distanceKm: 4.0, isLargeVolume: false);
        total.ShouldBe(1200); // 600 + 4 * 150
        payout.ShouldBe(960); // 80%
        margin.ShouldBe(240); // 20%
        (payout + margin).ShouldBe(total);
    }

    [Fact]
    public void Rede_MAWI_bloqueia_codigo_na_terceira_tentativa_e_exige_foto_e_suporte_RN_LOG_03()
    {
        var now = DateTimeOffset.UtcNow;
        var delivery = Domain.Delivery.AssignNetwork(
            Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
            requiresAgeCheck: false,
            deliveryFeeCents: 1200, courierPayoutCents: 960, platformMarginCents: 240,
            pickupStoreName: "Pizzaria", pickupAddress: "Rua A, 1",
            destinationDistrict: "Centro", destinationCity: "Cidade Exemplo", destinationState: "SP",
            estimatedDistanceKm: 2.0, now: now);

        delivery.ConfirmPickup(now).IsSuccess.ShouldBeTrue();

        // 1º e 2º erros => CodeWrong
        delivery.CompleteNetwork("4321", "0000", now).Error.ShouldBe(DeliveryErrors.CodeWrong);
        delivery.CompleteNetwork("4321", "1111", now).Error.ShouldBe(DeliveryErrors.CodeWrong);
        delivery.CodeLocked.ShouldBeFalse();

        // 3º erro => CodeAttemptsExceeded (RN-LOG-03 / CA-LOG-03)
        delivery.CompleteNetwork("4321", "2222", now).Error.ShouldBe(DeliveryErrors.CodeAttemptsExceeded);
        delivery.CodeLocked.ShouldBeTrue();

        // Sem foto falha; com foto e nota do suporte conclui
        delivery.CompleteNetworkWithSupport("Suporte #123 autorizou", now).Error.ShouldBe(DeliveryErrors.PhotoRequired);
        delivery.AttachProofPhoto("private/deliveries/test/proof.jpg").IsSuccess.ShouldBeTrue();
        delivery.CompleteNetworkWithSupport("Suporte #123 confirmou entrega no local", now).IsSuccess.ShouldBeTrue();
        delivery.Status.ShouldBe(DeliveryStatus.Delivered);
        delivery.ConfirmedWithCode.ShouldBeFalse();
    }

    [Fact]
    public void ExtractDistrict_extrai_apenas_bairro_sem_rua_RN_LOG_04()
    {
        DispatchScorer.ExtractDistrict("Rua das Flores, 123 - Jardim Ipês, Cidade Exemplo - SP").ShouldBe("Jardim Ipês");
        DispatchScorer.ExtractDistrict("Av. Brasil, 400 - Centro").ShouldBe("Centro");
    }
}
