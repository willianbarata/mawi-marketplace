using Mawi.Market.Modules.Sellers.Domain;
using Shouldly;

namespace Mawi.Market.Modules.Sellers.UnitTests;

/// <summary>SPEC-SEL-002 — horário, pausa e fechamento manual, sem banco.</summary>
public sealed class StoreClockTests
{
    private static readonly TimeZoneInfo Zone = TimeZoneInfo.FindSystemTimeZoneById("America/Sao_Paulo");

    /// <summary>Hora local de Brasília (UTC−3, sem horário de verão) em UTC.</summary>
    private static DateTimeOffset Local(int year, int month, int day, int hour, int minute = 0) =>
        new DateTimeOffset(year, month, day, hour, minute, 0, TimeSpan.FromHours(-3)).ToUniversalTime();

    private static Shift S(int openH, int closeH) => new(new TimeOnly(openH, 0), new TimeOnly(closeH, 0));

    private static OpeningHours Hours(params DayHours[] week) => OpeningHours.Create(week, null).Value;

    [Fact]
    public void CA_SEL2_01_Fora_do_turno_a_loja_esta_fechada_e_informa_a_proxima_abertura()
    {
        var hours = Hours(new DayHours(DayOfWeek.Monday, [S(11, 15), S(18, 23)]));
        var monday = new DateTime(2026, 12, 14); // segunda-feira
        monday.DayOfWeek.ShouldBe(DayOfWeek.Monday);

        var status = StoreClock.StatusAt(hours, null, null, Local(2026, 12, 14, 16), Zone);
        status.State.ShouldBe(StoreState.Closed);
        status.Until.ShouldBe(Local(2026, 12, 14, 18));

        StoreClock.StatusAt(hours, null, null, Local(2026, 12, 14, 12), Zone).IsOpen.ShouldBeTrue();
        StoreClock.StatusAt(hours, null, null, Local(2026, 12, 14, 23), Zone).IsOpen.ShouldBeFalse();
    }

    [Fact]
    public void CA_SEL2_02_Pausa_de_30_min_termina_sozinha()
    {
        var seller = SellerDomainTestsAccess.NewSeller();
        var now = Local(2026, 12, 14, 20);
        seller.Pause(Guid.CreateVersion7(), 30, now).IsSuccess.ShouldBeTrue();

        var paused = seller.StatusAt(now.AddMinutes(10), Zone);
        paused.State.ShouldBe(StoreState.Paused);
        paused.Until.ShouldBe(now.AddMinutes(30));
        seller.StatusAt(now.AddMinutes(30), Zone).IsOpen.ShouldBeTrue();

        seller.Pause(null, 45, now).Error.Code.ShouldBe("sellers.pause_invalid");
    }

    [Fact]
    public void CA_SEL2_03_Fechada_manualmente_continua_fechada_no_horario_de_abrir()
    {
        var hours = Hours(new DayHours(DayOfWeek.Monday, [S(18, 23)]));
        var closedAt = Local(2026, 12, 14, 15);

        StoreClock.StatusAt(hours, closedAt, null, Local(2026, 12, 14, 19), Zone).State.ShouldBe(StoreState.ClosedManually);
        StoreClock.StatusAt(hours, null, null, Local(2026, 12, 14, 19), Zone).IsOpen.ShouldBeTrue();
    }

    [Fact]
    public void CA_SEL2_04_Turno_que_passa_da_meia_noite_vale_na_madrugada_seguinte()
    {
        var hours = Hours(new DayHours(DayOfWeek.Friday, [S(18, 2)]));

        StoreClock.StatusAt(hours, null, null, Local(2026, 12, 19, 1, 30), Zone).IsOpen.ShouldBeTrue(); // sábado 01:30
        StoreClock.StatusAt(hours, null, null, Local(2026, 12, 19, 2, 30), Zone).IsOpen.ShouldBeFalse();
        StoreClock.StatusAt(hours, null, null, Local(2026, 12, 18, 23), Zone).IsOpen.ShouldBeTrue(); // sexta 23:00
    }

    [Fact]
    public void RN_SEL2_02_Excecao_do_dia_vale_sobre_o_horario_da_semana()
    {
        var hours = OpeningHours.Create([new DayHours(DayOfWeek.Friday, [S(18, 23)])], [new SpecialDay(new DateOnly(2026, 12, 25), [])]).Value;

        StoreClock.StatusAt(hours, null, null, Local(2026, 12, 25, 19), Zone).IsOpen.ShouldBeFalse(); // Natal, sexta
        StoreClock.StatusAt(hours, null, null, Local(2026, 12, 18, 19), Zone).IsOpen.ShouldBeTrue();
    }

    [Fact]
    public void RN_SEL2_01_Turnos_sobrepostos_ou_demais_sao_recusados()
    {
        OpeningHours.Create([new DayHours(DayOfWeek.Monday, [S(11, 15), S(14, 18)])], null).IsFailure.ShouldBeTrue();
        OpeningHours.Create([new DayHours(DayOfWeek.Monday, [S(6, 8), S(9, 10), S(11, 12), S(13, 14)])], null).IsFailure.ShouldBeTrue();
        OpeningHours.Create([new DayHours(DayOfWeek.Monday, [S(10, 10)])], null).IsFailure.ShouldBeTrue();
    }

    [Fact]
    public void RN_SEL2_03_Sem_horario_cadastrado_fica_aberta()
    {
        StoreClock.StatusAt(null, null, null, Local(2026, 12, 14, 4), Zone).IsOpen.ShouldBeTrue();
    }
}

internal static class SellerDomainTestsAccess
{
    public static Seller NewSeller() =>
        Seller.Create(Mawi.Market.SharedKernel.ValueObjects.Cnpj.Create("11222333000181").Value, new CompanyRecord("Forno LTDA", "Forno", null, true), Guid.CreateVersion7(), DateTimeOffset.UtcNow).Value;
}
