using FluentValidation;
using Mawi.Market.Application.Messaging;
using Mawi.Market.Modules.Identity.Contracts;
using Mawi.Market.Modules.Identity.Domain;
using Mawi.Market.SharedKernel.Results;
using Mawi.Market.SharedKernel.Time;
using Mawi.Market.SharedKernel.ValueObjects;

namespace Mawi.Market.Modules.Identity.Application;

public sealed record OtpRequested(int ExpiresInSeconds, string Channel);

public sealed record AuthTokens(string AccessToken, int ExpiresInSeconds, string RefreshToken, Guid AccountId, bool IsNewAccount, string? Name);

internal static class PhoneRules
{
    public static Result<Phone> Parse(string? input)
    {
        var phone = Phone.Create(input);
        return phone.IsSuccess && phone.Value.IsMobile ? phone.Value : IdentityErrors.InvalidPhone;
    }
}

/// <summary>Pede um código por WhatsApp/SMS (RN-IDN-02, CA-IDN-04).</summary>
public sealed record RequestOtpCommand(string Phone, string? IpAddress) : ICommand<OtpRequested>;

internal sealed class RequestOtpHandler(
    IAccountRepository accounts,
    IOtpChallengeRepository challenges,
    IIdentityUnitOfWork unitOfWork,
    IAuthSecrets secrets,
    IOtpSender sender,
    IBanRegistry bans,
    IdentityOptions options,
    IClock clock) : ICommandHandler<RequestOtpCommand, OtpRequested>
{
    public async Task<Result<OtpRequested>> Handle(RequestOtpCommand request, CancellationToken cancellationToken)
    {
        var parsed = PhoneRules.Parse(request.Phone);
        if (parsed.IsFailure)
        {
            return parsed.Error;
        }

        var phone = parsed.Value.Value;
        var now = clock.UtcNow;
        if (await bans.IsPhoneBannedAsync(phone, cancellationToken))
        {
            return IdentityErrors.AccountBanned;
        }

        if (await challenges.LockedUntilAsync(phone, now, cancellationToken) is not null)
        {
            return IdentityErrors.OtpLocked;
        }

        if (await accounts.FindByPhoneAsync(phone, cancellationToken) is { Status: AccountStatus.Blocked })
        {
            return IdentityErrors.LoginUnavailable;
        }

        var hourAgo = now.AddHours(-1);
        var issued = await challenges.IssuedForPhoneSinceAsync(phone, hourAgo, cancellationToken);
        if (issued.Count >= options.MaxOtpPerPhonePerHour)
        {
            return IdentityErrors.OtpRateLimitedFor(issued.Min().AddHours(1) - now);
        }

        if (request.IpAddress is { } ip && await challenges.CountForIpSinceAsync(ip, hourAgo, cancellationToken) >= options.MaxOtpPerIpPerHour)
        {
            return IdentityErrors.OtpRateLimited;
        }

        var code = secrets.NewOtpCode();
        var channel = await sender.SendAsync(phone, code, cancellationToken);
        challenges.Add(OtpChallenge.Issue(phone, secrets.HashOtp(phone, code), channel, request.IpAddress, now));
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return new OtpRequested((int)OtpChallenge.Lifetime.TotalSeconds, channel == OtpChannel.WhatsApp ? "whatsapp" : "sms");
    }
}

/// <summary>Confirma o código: entra na conta do telefone ou cria a conta (CA-IDN-01..03, 06).</summary>
public sealed record VerifyOtpCommand(string Phone, string Code, string App, string DeviceId, string? DeviceName, string? Platform, string? IpAddress)
    : ICommand<AuthTokens>;

internal sealed class VerifyOtpValidator : AbstractValidator<VerifyOtpCommand>
{
    public VerifyOtpValidator()
    {
        RuleFor(x => x.Code).NotEmpty().WithMessage("Informe o código.")
            .Length(OtpChallenge.CodeLength).WithMessage($"O código tem {OtpChallenge.CodeLength} dígitos.");
        RuleFor(x => x.App).Must(app => ClientApps.All.Contains(app)).WithMessage("Aplicativo desconhecido.");
        RuleFor(x => x.DeviceId).NotEmpty().WithMessage("Aparelho não identificado.").MaximumLength(100);
        RuleFor(x => x.Platform).MaximumLength(20);
    }
}

internal sealed class VerifyOtpHandler(
    IAccountRepository accounts,
    IOtpChallengeRepository challenges,
    ISessionRepository sessions,
    IIdentityUnitOfWork unitOfWork,
    IAuthSecrets secrets,
    IAccessTokenIssuer tokens,
    IBanRegistry bans,
    IClock clock) : ICommandHandler<VerifyOtpCommand, AuthTokens>
{
    public async Task<Result<AuthTokens>> Handle(VerifyOtpCommand request, CancellationToken cancellationToken)
    {
        var parsed = PhoneRules.Parse(request.Phone);
        if (parsed.IsFailure)
        {
            return parsed.Error;
        }

        var phone = parsed.Value;
        var now = clock.UtcNow;
        if (await bans.IsPhoneBannedAsync(phone.Value, cancellationToken)
            || await bans.IsDeviceBannedAsync(request.DeviceId, cancellationToken))
        {
            return IdentityErrors.AccountBanned;
        }

        if (await challenges.LockedUntilAsync(phone.Value, now, cancellationToken) is not null)
        {
            return IdentityErrors.OtpLocked;
        }

        var challenge = await challenges.GetLatestOpenAsync(phone.Value, now, cancellationToken);
        if (challenge is null)
        {
            return IdentityErrors.OtpExpired;
        }

        var verified = challenge.Verify(secrets.OtpMatches(challenge.CodeHash, phone.Value, request.Code.Trim()), now);
        if (verified.IsFailure)
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
            return verified.Error;
        }

        var account = await accounts.FindByPhoneAsync(phone.Value, cancellationToken);
        var isNew = account is null;
        if (account is null)
        {
            account = Account.Register(phone, now);
            accounts.Add(account);
        }
        else if (!account.IsActive)
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
            return IdentityErrors.LoginUnavailable;
        }

        var (secret, hash) = secrets.NewRefreshSecret();
        var session = Session.Start(account.Id, request.App, request.DeviceId, request.DeviceName, request.Platform, request.IpAddress, hash, now);
        sessions.Add(session);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        var access = await tokens.IssueAsync(account, session, cancellationToken);
        return new AuthTokens(access.Token, access.ExpiresInSeconds, RefreshTokenFormat.Compose(session.Id, secret), account.Id.Value, isNew, account.Name);
    }
}

/// <summary>Troca o token de renovação por um novo par de tokens (RN-IDN-05, CA-IDN-05/06).</summary>
public sealed record RefreshSessionCommand(string RefreshToken, string App, string? IpAddress) : ICommand<AuthTokens>;

internal sealed class RefreshSessionHandler(
    IAccountRepository accounts,
    ISessionRepository sessions,
    IIdentityUnitOfWork unitOfWork,
    IAuthSecrets secrets,
    IAccessTokenIssuer tokens,
    IClock clock) : ICommandHandler<RefreshSessionCommand, AuthTokens>
{
    public async Task<Result<AuthTokens>> Handle(RefreshSessionCommand request, CancellationToken cancellationToken)
    {
        if (!RefreshTokenFormat.TryParse(request.RefreshToken, out var sessionId, out var presented))
        {
            return IdentityErrors.SessionInvalid;
        }

        var session = await sessions.GetAsync(sessionId, cancellationToken);
        if (session is null)
        {
            return IdentityErrors.SessionInvalid;
        }

        var now = clock.UtcNow;
        var account = await accounts.GetAsync(session.AccountId, cancellationToken);
        if (account is not { IsActive: true })
        {
            session.Revoke(now);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            return account is { Status: AccountStatus.Blocked } ? IdentityErrors.LoginUnavailable : IdentityErrors.SessionInvalid;
        }

        var (secret, hash) = secrets.NewRefreshSecret();
        var rotated = session.Rotate(secrets.RefreshMatches(session.RefreshTokenHash, presented), request.App, hash, request.IpAddress, now);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        if (rotated.IsFailure)
        {
            return rotated.Error;
        }

        var access = await tokens.IssueAsync(account, session, cancellationToken);
        return new AuthTokens(access.Token, access.ExpiresInSeconds, RefreshTokenFormat.Compose(session.Id, secret), account.Id.Value, false, account.Name);
    }
}
