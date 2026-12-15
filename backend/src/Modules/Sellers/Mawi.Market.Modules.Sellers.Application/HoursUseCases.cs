using System.Globalization;
using Mawi.Market.Application.Abstractions;
using Mawi.Market.Application.Messaging;
using Mawi.Market.Modules.Audit.Contracts;
using Mawi.Market.Modules.Sellers.Contracts;
using Mawi.Market.Modules.Sellers.Domain;
using Mawi.Market.SharedKernel.Results;
using Mawi.Market.SharedKernel.Time;

namespace Mawi.Market.Modules.Sellers.Application;

/// <summary>Turno em "HH:mm". Fechamento menor ou igual à abertura passa da meia-noite.</summary>
public sealed record ShiftDto(string Opens, string Closes);

/// <summary>Dia da semana: 0 = domingo … 6 = sábado.</summary>
public sealed record DayHoursDto(int Day, IReadOnlyList<ShiftDto> Shifts);

/// <summary>Exceção por data; sem turnos = fechado o dia todo.</summary>
public sealed record SpecialDayDto(DateOnly Date, IReadOnlyList<ShiftDto> Shifts);

public sealed record OpeningHoursDto(IReadOnlyList<DayHoursDto> Week, IReadOnlyList<SpecialDayDto> Exceptions);

/// <summary>Estado efetivo (open, closed, paused, closed_manually) e quando muda.</summary>
public sealed record StoreStatusDto(string State, DateTimeOffset? Until);

public sealed record StoreHoursDto(OpeningHoursDto? Hours, StoreStatusDto Status, IReadOnlyList<int> PauseOptions);

internal static class Hours
{
    public static readonly TimeZoneInfo Zone = TimeZoneInfo.FindSystemTimeZoneById(SellersModuleInfo.PilotTimeZone);

    public static string State(StoreState state) => state switch
    {
        StoreState.Open => StoreStates.Open,
        StoreState.Paused => StoreStates.Paused,
        StoreState.ClosedManually => StoreStates.ClosedManually,
        _ => StoreStates.Closed,
    };

    public static StoreStatusDto Status(StoreStatus status) => new(State(status.State), status.Until);

    /// <summary>Loja fora da vitrine nunca está aberta (RN-SEL2-03).</summary>
    public static StoreStatus Effective(Seller seller, bool visible, DateTimeOffset now) =>
        visible ? seller.StatusAt(now, Zone) : new StoreStatus(StoreState.Closed, null);

    public static OpeningHoursDto? ToDto(OpeningHours? hours) => hours is null
        ? null
        : new OpeningHoursDto(
            hours.Week.Select(d => new DayHoursDto((int)d.Day, d.Shifts.Select(Shift).ToList())).ToList(),
            hours.Exceptions.Select(e => new SpecialDayDto(e.Date, e.Shifts.Select(Shift).ToList())).ToList());

    public static Result<OpeningHours?> Parse(OpeningHoursDto? dto)
    {
        if (dto is null)
        {
            return Result.Success<OpeningHours?>(null);
        }

        var week = new List<DayHours>();
        foreach (var day in dto.Week ?? [])
        {
            if (day.Day is < 0 or > 6 || ParseShifts(day.Shifts) is not { } shifts)
            {
                return SellerErrors.InvalidHours;
            }

            week.Add(new DayHours((DayOfWeek)day.Day, shifts));
        }

        var exceptions = new List<SpecialDay>();
        foreach (var day in dto.Exceptions ?? [])
        {
            if (ParseShifts(day.Shifts) is not { } shifts)
            {
                return SellerErrors.InvalidHours;
            }

            exceptions.Add(new SpecialDay(day.Date, shifts));
        }

        var hours = OpeningHours.Create(week, exceptions);
        return hours.IsSuccess ? hours.Value : hours.Error;
    }

    private static ShiftDto Shift(Shift s) => new(s.Opens.ToString("HH:mm", CultureInfo.InvariantCulture), s.Closes.ToString("HH:mm", CultureInfo.InvariantCulture));

    private static List<Shift>? ParseShifts(IReadOnlyList<ShiftDto>? shifts)
    {
        var result = new List<Shift>();
        foreach (var s in shifts ?? [])
        {
            if (!TimeOnly.TryParseExact(s.Opens, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var opens)
                || !TimeOnly.TryParseExact(s.Closes, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var closes))
            {
                return null;
            }

            result.Add(new Shift(opens, closes));
        }

        return result;
    }
}

public sealed record GetStoreHoursQuery : IQuery<StoreHoursDto>;

internal sealed class GetStoreHoursHandler(ISellerRepository sellers, ISellerContext context, ICurrentUser user, ISellerDirectory directory, IClock clock)
    : IQueryHandler<GetStoreHoursQuery, StoreHoursDto>
{
    public async Task<Result<StoreHoursDto>> Handle(GetStoreHoursQuery request, CancellationToken cancellationToken)
    {
        var access = await Store.LoadAsync(sellers, context, user, cancellationToken);
        if (access.IsFailure)
        {
            return access.Error;
        }

        var seller = access.Value.Seller;
        var visible = await directory.FindVisibleAsync(seller.Id.Value, cancellationToken) is not null;
        return new StoreHoursDto(Hours.ToDto(seller.OpeningHours), Hours.Status(Hours.Effective(seller, visible, clock.UtcNow)), Seller.PauseMinutes.Order().ToList());
    }
}

/// <summary>Horário semanal e exceções (RN-SEL2-01/02). Nulo apaga o horário. Só dono/gerente (CA-SEL2-05).</summary>
public sealed record SetOpeningHoursCommand(OpeningHoursDto? Hours) : ICommand;

internal sealed class SetOpeningHoursHandler(ISellerRepository sellers, ISellersUnitOfWork unitOfWork, ISellerContext context, ICurrentUser user, IAuditTrail audit)
    : ICommandHandler<SetOpeningHoursCommand>
{
    public async Task<Result> Handle(SetOpeningHoursCommand request, CancellationToken cancellationToken)
    {
        var access = await Store.LoadAsync(sellers, context, user, cancellationToken);
        if (access.IsFailure)
        {
            return access.Error;
        }

        var hours = Hours.Parse(request.Hours);
        if (hours.IsFailure)
        {
            return hours.Error;
        }

        var seller = access.Value.Seller;
        var set = seller.SetOpeningHours(access.Value.Member, hours.Value);
        if (set.IsFailure)
        {
            return set;
        }

        audit.Record(new AuditChange(seller.Id.Value, "seller", seller.Id.Value, "seller.hours_changed", null, Changes.One("hours", hours.Value is null ? null : "updated")));
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

public enum StoreSwitch
{
    Pause,
    Resume,
    CloseNow,
    Reopen,
}

/// <summary>Pausar/retomar e fechar/reabrir agora: qualquer membro, com auditoria (RN-SEL2-04/05).</summary>
public sealed record SwitchStoreCommand(StoreSwitch Action, int? Minutes, string? Reason) : ICommand<StoreStatusDto>;

internal sealed class SwitchStoreHandler(ISellerRepository sellers, ISellersUnitOfWork unitOfWork, ISellerContext context, ICurrentUser user, ISellerDirectory directory, IClock clock, IAuditTrail audit)
    : ICommandHandler<SwitchStoreCommand, StoreStatusDto>
{
    public async Task<Result<StoreStatusDto>> Handle(SwitchStoreCommand request, CancellationToken cancellationToken)
    {
        var access = await Store.LoadAsync(sellers, context, user, cancellationToken);
        if (access.IsFailure)
        {
            return access.Error;
        }

        var seller = access.Value.Seller;
        var member = access.Value.Member;
        var now = clock.UtcNow;
        string action;
        switch (request.Action)
        {
            case StoreSwitch.Pause:
                var paused = seller.Pause(member.AccountId, request.Minutes ?? 0, now);
                if (paused.IsFailure)
                {
                    return paused.Error;
                }

                action = "seller.paused";
                break;
            case StoreSwitch.Resume:
                seller.Resume();
                action = "seller.resumed";
                break;
            case StoreSwitch.CloseNow:
                seller.CloseNow(member.AccountId, now);
                action = "seller.closed_now";
                break;
            default:
                seller.Reopen();
                action = "seller.reopened";
                break;
        }

        var after = new Dictionary<string, string?>
        {
            ["pausedUntil"] = seller.PausedUntil?.ToString("O", CultureInfo.InvariantCulture),
            ["reason"] = string.IsNullOrWhiteSpace(request.Reason) ? null : request.Reason.Trim()[..Math.Min(request.Reason.Trim().Length, Seller.ReasonMaxLength)],
        };
        audit.Record(new AuditChange(seller.Id.Value, "seller", seller.Id.Value, action, null, after));
        await unitOfWork.SaveChangesAsync(cancellationToken);

        var visible = await directory.FindVisibleAsync(seller.Id.Value, cancellationToken) is not null;
        return Hours.Status(Hours.Effective(seller, visible, now));
    }
}
