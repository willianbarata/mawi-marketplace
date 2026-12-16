using FluentValidation;
using Mawi.Market.Application.Abstractions;
using Mawi.Market.Application.Events;
using Mawi.Market.Application.Messaging;
using Mawi.Market.Modules.Identity.Contracts;
using Mawi.Market.Modules.Audit.Contracts;
using Mawi.Market.Modules.Identity.Domain;
using Mawi.Market.SharedKernel.Results;
using Mawi.Market.SharedKernel.Time;
using Mawi.Market.SharedKernel.ValueObjects;

namespace Mawi.Market.Modules.Identity.Application;

public sealed record MeDto(Guid Id, string? Phone, string? Name, string? Email, DateOnly? BirthDate, string? CpfMasked, DateTimeOffset RegisteredAt);

public sealed record SessionDto(Guid Id, string App, string? DeviceName, string? Platform, DateTimeOffset StartedAt, DateTimeOffset LastSeenAt, bool Current);

internal static class Me
{
    public static async Task<Result<Account>> LoadAsync(IAccountRepository accounts, ICurrentUser user, CancellationToken cancellationToken)
    {
        var account = user.UserId is { } id ? await accounts.GetAsync(new AccountId(id), cancellationToken) : null;
        return account is { IsActive: true } ? account : IdentityErrors.AccountNotFound;
    }
}

public sealed record GetMeQuery : IQuery<MeDto>;

internal sealed class GetMeHandler(IAccountRepository accounts, ICurrentUser user) : IQueryHandler<GetMeQuery, MeDto>
{
    public async Task<Result<MeDto>> Handle(GetMeQuery request, CancellationToken cancellationToken)
    {
        var loaded = await Me.LoadAsync(accounts, user, cancellationToken);
        if (loaded.IsFailure)
        {
            return loaded.Error;
        }

        var a = loaded.Value;
        var phone = a.Phone is null ? null : Phone.Create(a.Phone) is { IsSuccess: true } p ? p.Value.Formatted : a.Phone;
        var cpf = a.Cpf is null ? null : Cpf.Create(a.Cpf).Value.Masked;
        return new MeDto(a.Id.Value, phone, a.Name, a.Email, a.BirthDate, cpf, a.RegisteredAt);
    }
}

public sealed record UpdateMeCommand(string? Name, string? Email, DateOnly? BirthDate) : ICommand;

internal sealed class UpdateMeHandler(IAccountRepository accounts, IIdentityUnitOfWork unitOfWork, ICurrentUser user, IClock clock)
    : ICommandHandler<UpdateMeCommand>
{
    public async Task<Result> Handle(UpdateMeCommand request, CancellationToken cancellationToken)
    {
        var loaded = await Me.LoadAsync(accounts, user, cancellationToken);
        if (loaded.IsFailure)
        {
            return loaded.Error;
        }

        var updated = loaded.Value.UpdateProfile(request.Name, request.Email, request.BirthDate, DateOnly.FromDateTime(clock.UtcNow.UtcDateTime));
        if (updated.IsFailure)
        {
            return updated;
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

/// <summary>Informa o CPF. CPF de outra conta é recusado e vai para verificação manual (RN-IDN-01, CA-IDN-07).</summary>
public sealed record SetCpfCommand(string Cpf) : ICommand;

internal sealed class SetCpfHandler(IAccountRepository accounts, IIdentityUnitOfWork unitOfWork, ICurrentUser user, IEventBus bus, IBanRegistry bans)
    : ICommandHandler<SetCpfCommand>
{
    public async Task<Result> Handle(SetCpfCommand request, CancellationToken cancellationToken)
    {
        var loaded = await Me.LoadAsync(accounts, user, cancellationToken);
        if (loaded.IsFailure)
        {
            return loaded.Error;
        }

        var cpf = Cpf.Create(request.Cpf);
        if (cpf.IsFailure)
        {
            return IdentityErrors.InvalidCpf;
        }

        if (await bans.IsCpfBannedAsync(cpf.Value.Value, cancellationToken))
        {
            return IdentityErrors.AccountBanned;
        }

        var account = loaded.Value;
        if (await accounts.FindIdByCpfAsync(cpf.Value.Value, cancellationToken) is { } owner && owner != account.Id)
        {
            bus.Publish(new CpfConflictIntegrationEvent(account.Id.Value, owner.Value));
            await unitOfWork.SaveChangesAsync(cancellationToken);
            return IdentityErrors.CpfInUse;
        }

        account.SetCpf(cpf.Value);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

public sealed record ListMySessionsQuery(Guid? CurrentSessionId) : IQuery<IReadOnlyList<SessionDto>>;

internal sealed class ListMySessionsHandler(ISessionRepository sessions, ICurrentUser user, IClock clock)
    : IQueryHandler<ListMySessionsQuery, IReadOnlyList<SessionDto>>
{
    public async Task<Result<IReadOnlyList<SessionDto>>> Handle(ListMySessionsQuery request, CancellationToken cancellationToken)
    {
        if (user.UserId is not { } id)
        {
            return IdentityErrors.AccountNotFound;
        }

        var list = await sessions.ListActiveAsync(new AccountId(id), clock.UtcNow, cancellationToken);
        return list
            .OrderByDescending(s => s.LastSeenAt)
            .Select(s => new SessionDto(s.Id.Value, s.App, s.DeviceName, s.Platform, s.StartedAt, s.LastSeenAt, s.Id.Value == request.CurrentSessionId))
            .ToList();
    }
}

/// <summary>Encerra uma sessão da própria conta (CA-IDN-05). Também usado no "Sair".</summary>
public sealed record RevokeMySessionCommand(Guid SessionId) : ICommand;

internal sealed class RevokeMySessionHandler(ISessionRepository sessions, IIdentityUnitOfWork unitOfWork, ICurrentUser user, IEventBus bus, IClock clock)
    : ICommandHandler<RevokeMySessionCommand>
{
    public async Task<Result> Handle(RevokeMySessionCommand request, CancellationToken cancellationToken)
    {
        var session = await sessions.GetAsync(new SessionId(request.SessionId), cancellationToken);
        if (session is null || user.UserId is not { } id || session.AccountId != new AccountId(id))
        {
            return IdentityErrors.SessionNotFound;
        }

        session.Revoke(clock.UtcNow);
        bus.Publish(new SessionRevokedIntegrationEvent(session.AccountId.Value, session.Id.Value, session.DeviceId));
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

/// <summary>Exclusão da conta pelo titular (RN-IDN-04, CA-IDN-08): anonimiza e encerra todas as sessões.</summary>
public sealed record DeleteMyAccountCommand : ICommand;

internal sealed class DeleteMyAccountHandler(IAccountRepository accounts, ISessionRepository sessions, IIdentityUnitOfWork unitOfWork, ICurrentUser user, IEventBus bus, IClock clock)
    : ICommandHandler<DeleteMyAccountCommand>
{
    public async Task<Result> Handle(DeleteMyAccountCommand request, CancellationToken cancellationToken)
    {
        var loaded = await Me.LoadAsync(accounts, user, cancellationToken);
        if (loaded.IsFailure)
        {
            return loaded.Error;
        }

        var now = clock.UtcNow;
        loaded.Value.Delete(now);
        foreach (var session in await sessions.ListActiveAsync(loaded.Value.Id, now, cancellationToken))
        {
            session.Revoke(now);
            bus.Publish(new SessionRevokedIntegrationEvent(session.AccountId.Value, session.Id.Value, session.DeviceId));
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

/// <summary>Operador bloqueia uma conta: sem código novo e sem renovar sessão (RN-IDN-07).</summary>
public sealed record BlockAccountCommand(Guid AccountId, string Reason) : ICommand;

internal sealed class BlockAccountValidator : AbstractValidator<BlockAccountCommand>
{
    public BlockAccountValidator() =>
        RuleFor(x => x.Reason).NotEmpty().WithMessage("Informe o motivo.").MaximumLength(500);
}

internal sealed class BlockAccountHandler(IAccountRepository accounts, ISessionRepository sessions, IIdentityUnitOfWork unitOfWork, IEventBus bus, IClock clock, IAuditTrail audit)
    : ICommandHandler<BlockAccountCommand>
{
    public async Task<Result> Handle(BlockAccountCommand request, CancellationToken cancellationToken)
    {
        var account = await accounts.GetAsync(new AccountId(request.AccountId), cancellationToken);
        if (account is null)
        {
            return IdentityErrors.AccountNotFound;
        }

        var blocked = account.Block(request.Reason);
        if (blocked.IsFailure)
        {
            return blocked;
        }

        var now = clock.UtcNow;
        foreach (var session in await sessions.ListActiveAsync(account.Id, now, cancellationToken))
        {
            session.Revoke(now);
            bus.Publish(new SessionRevokedIntegrationEvent(session.AccountId.Value, session.Id.Value, session.DeviceId));
        }

        audit.Record(new AuditChange(null, "account", request.AccountId, "account.blocked", After: new Dictionary<string, string?> { ["reason"] = request.Reason }));
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

public sealed record UnblockAccountCommand(Guid AccountId) : ICommand;

internal sealed class UnblockAccountHandler(IAccountRepository accounts, IIdentityUnitOfWork unitOfWork, IAuditTrail audit) : ICommandHandler<UnblockAccountCommand>
{
    public async Task<Result> Handle(UnblockAccountCommand request, CancellationToken cancellationToken)
    {
        var account = await accounts.GetAsync(new AccountId(request.AccountId), cancellationToken);
        if (account is null)
        {
            return IdentityErrors.AccountNotFound;
        }

        account.Unblock();
        audit.Record(new AuditChange(null, "account", request.AccountId, "account.unblocked"));
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

/// <summary>Eventos de domínio → eventos de integração (Outbox, mesma transação).</summary>
internal sealed class PublishIdentityEvents(IEventBus bus) :
    IDomainEventHandler<AccountCreated>,
    IDomainEventHandler<AccountDeleted>,
    IDomainEventHandler<AccountBlocked>,
    IDomainEventHandler<OtpLockedOut>
{
    public Task Handle(AccountCreated domainEvent, CancellationToken cancellationToken) =>
        Publish(new AccountCreatedIntegrationEvent(domainEvent.AccountId.Value));

    public Task Handle(AccountDeleted domainEvent, CancellationToken cancellationToken) =>
        Publish(new AccountDeletedIntegrationEvent(domainEvent.AccountId.Value));

    public Task Handle(AccountBlocked domainEvent, CancellationToken cancellationToken) =>
        Publish(new AccountBlockedIntegrationEvent(domainEvent.AccountId.Value, domainEvent.Reason));

    public Task Handle(OtpLockedOut domainEvent, CancellationToken cancellationToken) =>
        Publish(new OtpLockedOutIntegrationEvent(MaskPhone(domainEvent.Phone), domainEvent.IpAddress));

    private Task Publish(Mawi.Market.SharedKernel.Events.IIntegrationEvent integrationEvent)
    {
        bus.Publish(integrationEvent);
        return Task.CompletedTask;
    }

    internal static string MaskPhone(string phone) => phone.Length > 4 ? new string('*', phone.Length - 4) + phone[^4..] : "****";
}
