using Mawi.Market.SharedKernel.Results;

namespace Mawi.Market.Modules.Sellers.Domain;

/// <summary>Turno de funcionamento. Fechamento menor ou igual à abertura = passa da meia-noite (RN-SEL2-01).</summary>
public sealed record Shift(TimeOnly Opens, TimeOnly Closes)
{
    public bool CrossesMidnight => Closes <= Opens;
}

/// <summary>Turnos de um dia da semana (0 a 3).</summary>
public sealed record DayHours(DayOfWeek Day, IReadOnlyList<Shift> Shifts);

/// <summary>Feriado ou exceção: turnos próprios na data; sem turnos = fechado o dia todo (RN-SEL2-02).</summary>
public sealed record SpecialDay(DateOnly Date, IReadOnlyList<Shift> Shifts);

/// <summary>Horário semanal da loja, na hora local da cidade (SPEC-SEL-002).</summary>
public sealed record OpeningHours(IReadOnlyList<DayHours> Week, IReadOnlyList<SpecialDay> Exceptions)
{
    public const int MaxShiftsPerDay = 3;
    public const int MaxExceptions = 60;

    public static Result<OpeningHours> Create(IReadOnlyList<DayHours> week, IReadOnlyList<SpecialDay>? exceptions)
    {
        exceptions ??= [];
        if (week.GroupBy(d => d.Day).Any(g => g.Count() > 1) || exceptions.GroupBy(e => e.Date).Any(g => g.Count() > 1) || exceptions.Count > MaxExceptions)
        {
            return SellerErrors.InvalidHours;
        }

        foreach (var shifts in week.Select(d => d.Shifts).Concat(exceptions.Select(e => e.Shifts)))
        {
            if (shifts.Count > MaxShiftsPerDay || shifts.Any(s => s.Opens == s.Closes) || Overlap(shifts))
            {
                return SellerErrors.InvalidHours;
            }
        }

        return new OpeningHours(
            week.Where(d => d.Shifts.Count > 0).OrderBy(d => d.Day).Select(d => d with { Shifts = d.Shifts.OrderBy(s => s.Opens).ToList() }).ToList(),
            exceptions.OrderBy(e => e.Date).Select(e => e with { Shifts = e.Shifts.OrderBy(s => s.Opens).ToList() }).ToList());
    }

    /// <summary>Turnos que valem na data (exceção tem prioridade sobre o dia da semana).</summary>
    public IReadOnlyList<Shift> ShiftsOn(DateOnly date) =>
        Exceptions.FirstOrDefault(e => e.Date == date)?.Shifts
        ?? Week.FirstOrDefault(d => d.Day == date.DayOfWeek)?.Shifts
        ?? [];

    private static bool Overlap(IReadOnlyList<Shift> shifts)
    {
        // Minutos do dia ocupados por cada turno (o que passa da meia-noite ocupa até 24:00 no dia em que começa).
        var ordered = shifts.OrderBy(s => s.Opens).ToList();
        for (var i = 1; i < ordered.Count; i++)
        {
            var previous = ordered[i - 1];
            if (previous.CrossesMidnight || ordered[i].Opens < previous.Closes)
            {
                return true;
            }
        }

        return false;
    }
}

public enum StoreState
{
    Open = 0,
    Closed = 1,
    Paused = 2,
    ClosedManually = 3,
}

/// <summary>Estado efetivo e quando muda: pausada até, ou próxima abertura (UTC).</summary>
public sealed record StoreStatus(StoreState State, DateTimeOffset? Until)
{
    public bool IsOpen => State == StoreState.Open;
}

/// <summary>RN-SEL2-03: fechada manualmente › pausada › horário do dia.</summary>
public static class StoreClock
{
    public static StoreStatus StatusAt(OpeningHours? hours, DateTimeOffset? manuallyClosedAt, DateTimeOffset? pausedUntil, DateTimeOffset utcNow, TimeZoneInfo zone)
    {
        if (manuallyClosedAt is not null)
        {
            return new StoreStatus(StoreState.ClosedManually, null);
        }

        if (pausedUntil is { } until && until > utcNow)
        {
            return new StoreStatus(StoreState.Paused, until);
        }

        // Sem horário cadastrado a loja segue aberta enquanto visível (comportamento da F1, SPEC-SEL-002 §9.1).
        if (hours is null)
        {
            return new StoreStatus(StoreState.Open, null);
        }

        var local = TimeZoneInfo.ConvertTime(utcNow, zone);
        var today = DateOnly.FromDateTime(local.DateTime);
        var time = TimeOnly.FromDateTime(local.DateTime);

        var openNow = hours.ShiftsOn(today).Any(s => s.CrossesMidnight ? time >= s.Opens : time >= s.Opens && time < s.Closes)
            || hours.ShiftsOn(today.AddDays(-1)).Any(s => s.CrossesMidnight && time < s.Closes);
        if (openNow)
        {
            return new StoreStatus(StoreState.Open, null);
        }

        return new StoreStatus(StoreState.Closed, NextOpening(hours, today, time, zone));
    }

    private static DateTimeOffset? NextOpening(OpeningHours hours, DateOnly today, TimeOnly time, TimeZoneInfo zone)
    {
        for (var offset = 0; offset <= 14; offset++)
        {
            var date = today.AddDays(offset);
            var next = hours.ShiftsOn(date).Where(s => offset > 0 || s.Opens > time).Select(s => (TimeOnly?)s.Opens).FirstOrDefault();
            if (next is { } opens)
            {
                var local = date.ToDateTime(opens);
                return new DateTimeOffset(local, zone.GetUtcOffset(local)).ToUniversalTime();
            }
        }

        return null;
    }
}
