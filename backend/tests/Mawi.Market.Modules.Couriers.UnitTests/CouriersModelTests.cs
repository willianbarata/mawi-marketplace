using Mawi.Market.Modules.Couriers.Domain;
using Shouldly;

namespace Mawi.Market.Modules.Couriers.UnitTests;

public sealed class CouriersModelTests
{
    private static readonly DateTimeOffset Now = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);

    private static string ValidCpf(int seed = 123456789)
    {
        var d = new int[11];
        var v = 100_000_000 + (Math.Abs(seed) % 899_999_999);
        for (var i = 8; i >= 0; i--)
        {
            d[i] = v % 10;
            v /= 10;
        }

        if (d.Take(9).Distinct().Count() == 1)
        {
            d[8] = (d[8] + 1) % 10;
        }

        var s1 = 0;
        for (var i = 0; i < 9; i++) s1 += d[i] * (10 - i);
        d[9] = s1 % 11 < 2 ? 0 : 11 - (s1 % 11);

        var s2 = 0;
        for (var i = 0; i < 10; i++) s2 += d[i] * (11 - i);
        d[10] = s2 % 11 < 2 ? 0 : 11 - (s2 % 11);
        return string.Concat(d);
    }

    [Fact]
    public void Cadastro_exige_cpf_valido_pix_do_proprio_cpf_e_placa_para_moto()
    {
        var cpf = ValidCpf(222333444);
        var otherCpf = ValidCpf(555666777);

        CourierProfile.Create(Guid.NewGuid(), "João Entregador", "11111111111", "11111111111", "Cidade Exemplo", "SP", CourierVehicleType.Bike, null, null, Now)
            .IsFailure.ShouldBeTrue();

        // Pix diferente do CPF falha (RN-LOG-06)
        CourierProfile.Create(Guid.NewGuid(), "João Entregador", cpf, otherCpf, "Cidade Exemplo", "SP", CourierVehicleType.Bike, null, null, Now)
            .Error.ShouldBe(CouriersErrors.PixMustMatchCpf);

        // Moto sem placa/modelo falha
        CourierProfile.Create(Guid.NewGuid(), "João Entregador", cpf, cpf, "Cidade Exemplo", "SP", CourierVehicleType.Motorcycle, null, null, Now)
            .Error.ShouldBe(CouriersErrors.VehicleDetailsRequired);

        var ok = CourierProfile.Create(Guid.NewGuid(), "João Entregador", cpf, cpf, "Cidade Exemplo", "SP", CourierVehicleType.Motorcycle, "ABC1D23", "CG 160", Now);
        ok.IsSuccess.ShouldBeTrue();
        ok.Value.RequiredDocumentKinds().ShouldContain(CourierDocKind.Cnh);
        ok.Value.RequiredDocumentKinds().ShouldContain(CourierDocKind.VehicleDoc);
    }

    [Fact]
    public void Documento_vencido_suspende_entregador_e_forca_offline_RN_LOG_07()
    {
        var cpf = ValidCpf(333444555);
        var profile = CourierProfile.Create(Guid.NewGuid(), "Maria Motoboy", cpf, cpf, "Cidade Exemplo", "SP", CourierVehicleType.Motorcycle, "XYZ9K88", "Factor 150", Now).Value;

        // Sem documentos -> submissão falha
        profile.Submit(Now).IsFailure.ShouldBeTrue();

        profile.AttachDocument(CourierDocKind.Selfie, "k1", "image/jpeg", null, Now);
        profile.AttachDocument(CourierDocKind.Cnh, "k2", "image/jpeg", Now.AddDays(10), Now);
        profile.AttachDocument(CourierDocKind.VehicleDoc, "k3", "image/jpeg", Now.AddDays(90), Now);
        profile.AttachDocument(CourierDocKind.BackgroundCheck, "k4", "application/pdf", Now.AddDays(180), Now);

        profile.Submit(Now).IsSuccess.ShouldBeTrue();
        profile.Approve(Now).IsSuccess.ShouldBeTrue();
        profile.SetOnline(true, -22.32, -49.07, Now).IsSuccess.ShouldBeTrue();
        profile.IsOnline.ShouldBeTrue();

        // Após 11 dias CNH venceu -> suspende e força offline
        profile.SuspendIfDocumentExpired(Now.AddDays(11)).ShouldBeTrue();
        profile.Status.ShouldBe(CourierStatus.SuspendedDocumentExpired);
        profile.IsOnline.ShouldBeFalse();

        // Tentar voltar online enquanto suspenso falha
        profile.SetOnline(true, -22.32, -49.07, Now.AddDays(11)).IsFailure.ShouldBeTrue();
    }

    [Fact]
    public void Sessao_online_e_taxa_de_aceite_calculam_corretamente()
    {
        var cpf = ValidCpf(444555666);
        var profile = CourierProfile.Create(Guid.NewGuid(), "Pedro Bike", cpf, cpf, "Cidade Exemplo", "SP", CourierVehicleType.Bike, null, null, Now).Value;

        profile.AcceptanceRate().ShouldBe(1.0);
        profile.RecordOfferOutcome(true, Now);
        profile.RecordOfferOutcome(false, Now.AddMinutes(1));
        profile.AcceptanceRate().ShouldBe(0.5);

        var session = CourierAvailabilitySession.Open(profile.Id, profile.AccountId, Now);
        session.Close(Now.AddHours(2));
        session.DurationSeconds(Now.AddHours(3)).ShouldBe(7200);
    }

    [Fact]
    public void Carteira_append_only_valida_pix_cpf_minimo_e_ganho_por_hora_RN_LOG_06()
    {
        var cpf = ValidCpf(777888999);
        var otherCpf = ValidCpf(111222333);
        var profile = CourierProfile.Create(Guid.NewGuid(), "Luciana Bike", cpf, cpf, "Cidade Exemplo", "SP", CourierVehicleType.Bike, null, null, Now).Value;

        var c1 = CourierLedgerEntry.DeliveryCredit(profile.Id, profile.AccountId, Guid.NewGuid(), 1500, Now);
        var c2 = CourierLedgerEntry.DeliveryCredit(profile.Id, profile.AccountId, Guid.NewGuid(), 2500, Now.AddMinutes(30));
        var balance = CourierWalletCalculator.AvailableBalance([c1, c2]);
        balance.ShouldBe(4000);

        // Saque abaixo do mínimo falha
        CourierPayout.Create(profile, 500, cpf, "k1", 1000, balance, Now).Error.ShouldBe(CourierWalletErrors.BelowMinimumWithdrawal);

        // Saque para CPF diferente falha (RN-LOG-06)
        CourierPayout.Create(profile, 2000, otherCpf, "k2", 1000, balance, Now).Error.ShouldBe(CourierWalletErrors.WithdrawalPixMustMatchCpf);

        // Saque acima do saldo falha
        CourierPayout.Create(profile, 5000, cpf, "k3", 1000, balance, Now).Error.ShouldBe(CourierWalletErrors.InsufficientBalance);

        // Saque válido cria payout pendente
        var payout = CourierPayout.Create(profile, 2000, cpf, "k4", 1000, balance, Now);
        payout.IsSuccess.ShouldBeTrue();
        payout.Value.Status.ShouldBe(CourierPayoutStatus.Pending);

        // Ganho por hora (docs/03 §6)
        CourierWalletCalculator.AverageEarningsPerHourCents(4000, 2.0).ShouldBe(2000);
    }
}
