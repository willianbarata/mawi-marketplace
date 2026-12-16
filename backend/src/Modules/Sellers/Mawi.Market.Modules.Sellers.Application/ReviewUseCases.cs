using Mawi.Market.Application.Abstractions;
using Mawi.Market.Application.Events;
using Mawi.Market.Application.Messaging;
using Mawi.Market.Modules.Audit.Contracts;
using Mawi.Market.Modules.Sellers.Contracts;
using Mawi.Market.Modules.Sellers.Domain;
using Mawi.Market.SharedKernel.Results;
using Mawi.Market.SharedKernel.Time;

namespace Mawi.Market.Modules.Sellers.Application;

/// <summary>Fila de revisão do backoffice (RN-SEL-04). Sem filtro: lojas em análise; "all": todas.</summary>
public sealed record ListSellersForReviewQuery(string? Status) : IQuery<IReadOnlyList<SellerReviewItemDto>>;

internal sealed class ListSellersForReviewHandler(ISellerRepository sellers) : IQueryHandler<ListSellersForReviewQuery, IReadOnlyList<SellerReviewItemDto>>
{
    public async Task<Result<IReadOnlyList<SellerReviewItemDto>>> Handle(ListSellersForReviewQuery request, CancellationToken cancellationToken)
    {
        SellerStatus? status = SellerStatus.InReview;
        if (request.Status is "all")
        {
            status = null;
        }
        else if (!string.IsNullOrEmpty(request.Status))
        {
            status = Map.ParseStatus(request.Status);
            if (status is null)
            {
                return Error.Validation("sellers.status_invalid", "Situação desconhecida.");
            }
        }

        var list = await sellers.ListByStatusAsync(status, cancellationToken);
        return list.OrderBy(s => s.SubmittedAt ?? s.CreatedAt).Select(Map.ReviewItem).ToList();
    }
}

public sealed record GetSellerForReviewQuery(Guid SellerId) : IQuery<SellerReviewDetailDto>;

internal sealed class GetSellerForReviewHandler(ISellerRepository sellers) : IQueryHandler<GetSellerForReviewQuery, SellerReviewDetailDto>
{
    public async Task<Result<SellerReviewDetailDto>> Handle(GetSellerForReviewQuery request, CancellationToken cancellationToken)
    {
        var s = await sellers.GetAsync(new SellerId(request.SellerId), cancellationToken);
        if (s is null)
        {
            return SellerErrors.NotFound;
        }

        return new SellerReviewDetailDto(
            Map.ReviewItem(s),
            s.Cnae,
            s.PublicPhone is null ? null : Map.FormatPhone(s.PublicPhone),
            Map.Address(s.Address),
            s.Members.Count,
            s.Licenses.OrderBy(l => l.ValidUntil).Select(Map.License).ToList(),
            s.Decisions.OrderByDescending(d => d.DecidedAt).Select(d => new DecisionDto(d.Decision, d.Reason, d.OperatorId, d.DecidedAt)).ToList(),
            Map.PublicFileUrl(s.LogoKey),
            Map.PublicFileUrl(s.LogoThumbKey),
            Map.PublicFileUrl(s.CoverKey),
            Map.PublicFileUrl(s.CoverThumbKey));
    }
}

public enum ReviewAction
{
    Approve,
    RequestChanges,
    Reject,
    Suspend,
}

/// <summary>Decisão do operador, sempre registrada com quem, quando e motivo (§6.7).</summary>
public sealed record DecideSellerCommand(Guid SellerId, ReviewAction Action, string? Reason) : ICommand;

internal sealed class DecideSellerHandler(ISellerRepository sellers, ISellersUnitOfWork unitOfWork, ICurrentUser user, IClock clock, IAuditTrail audit, IEventBus bus)
    : ICommandHandler<DecideSellerCommand>
{
    public async Task<Result> Handle(DecideSellerCommand request, CancellationToken cancellationToken)
    {
        var seller = await sellers.GetAsync(new SellerId(request.SellerId), cancellationToken);
        if (seller is null)
        {
            return SellerErrors.NotFound;
        }

        var statusBefore = Map.Status(seller.Status);
        var operatorId = user.UserId ?? Guid.Empty;
        var now = clock.UtcNow;
        var reason = request.Reason ?? string.Empty;
        var decided = request.Action switch
        {
            ReviewAction.Approve => seller.Approve(operatorId, now),
            ReviewAction.RequestChanges => seller.RequestChanges(operatorId, reason, now),
            ReviewAction.Reject => seller.Reject(operatorId, reason, now),
            _ => seller.Suspend(operatorId, reason, now),
        };
        if (decided.IsFailure)
        {
            return decided;
        }

        var after = new Dictionary<string, string?> { ["status"] = Map.Status(seller.Status) };
        if (request.Reason is { Length: > 0 })
        {
            after["reason"] = request.Reason;
        }

        audit.Record(new AuditChange(request.SellerId, "seller", request.SellerId, $"seller.{Map.Status(seller.Status)}", Changes.One("status", statusBefore), after));
        if (request.Action is ReviewAction.Approve or ReviewAction.Suspend)
        {
            bus.Publish(new SellerSearchChangedIntegrationEvent(request.SellerId));
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

public sealed record ReviewLicenseCommand(Guid SellerId, Guid LicenseId, bool Approve, string? Reason) : ICommand;

internal sealed class ReviewLicenseHandler(ISellerRepository sellers, ISellersUnitOfWork unitOfWork, ICurrentUser user, IClock clock, IAuditTrail audit)
    : ICommandHandler<ReviewLicenseCommand>
{
    public async Task<Result> Handle(ReviewLicenseCommand request, CancellationToken cancellationToken)
    {
        var seller = await sellers.GetAsync(new SellerId(request.SellerId), cancellationToken);
        if (seller is null)
        {
            return SellerErrors.NotFound;
        }

        var now = clock.UtcNow;
        var reviewed = seller.ReviewLicense(request.LicenseId, request.Approve, user.UserId ?? Guid.Empty, request.Reason, LocalDate.Today(now), now);
        if (reviewed.IsFailure)
        {
            return reviewed;
        }

        var license = seller.Licenses.Single(l => l.Id == request.LicenseId);
        audit.Record(new AuditChange(
            request.SellerId,
            "license",
            request.LicenseId,
            request.Approve ? "license.approved" : "license.rejected",
            After: new Dictionary<string, string?> { ["type"] = license.Type, ["number"] = license.Number, ["reason"] = request.Reason }));

        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

/// <summary>Rotina diária de licenças (RN-SEL-01, CA-SEL-02, CA-SEL-08). Devolve quantas lojas foram verificadas.</summary>
public sealed record CheckLicenseExpirationsCommand : ICommand<int>;

internal sealed class CheckLicenseExpirationsHandler(ISellerRepository sellers, ISellersUnitOfWork unitOfWork, IClock clock)
    : ICommandHandler<CheckLicenseExpirationsCommand, int>
{
    public async Task<Result<int>> Handle(CheckLicenseExpirationsCommand request, CancellationToken cancellationToken)
    {
        var now = clock.UtcNow;
        var today = LocalDate.Today(now);
        var list = await sellers.ListWithValidLicensesAsync(cancellationToken);
        foreach (var seller in list)
        {
            seller.CheckLicenses(today, now);
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        return list.Count;
    }
}

/// <summary>Eventos de domínio → eventos de integração (Outbox, mesma transação).</summary>
internal sealed class PublishSellerEvents(IEventBus bus) :
    IDomainEventHandler<SellerSubmitted>,
    IDomainEventHandler<SellerApproved>,
    IDomainEventHandler<SellerSuspended>,
    IDomainEventHandler<MemberInvited>,
    IDomainEventHandler<LicenseExpiring>,
    IDomainEventHandler<LicenseExpired>
{
    public Task Handle(SellerSubmitted domainEvent, CancellationToken cancellationToken) =>
        Publish(new SellerSubmittedIntegrationEvent(domainEvent.SellerId.Value, domainEvent.TradeName));

    public Task Handle(SellerApproved domainEvent, CancellationToken cancellationToken) =>
        Publish(new SellerApprovedIntegrationEvent(domainEvent.SellerId.Value));

    public Task Handle(SellerSuspended domainEvent, CancellationToken cancellationToken) =>
        Publish(new SellerSuspendedIntegrationEvent(domainEvent.SellerId.Value, domainEvent.Reason));

    public Task Handle(MemberInvited domainEvent, CancellationToken cancellationToken) =>
        Publish(new MemberInvitedIntegrationEvent(domainEvent.SellerId.Value, domainEvent.InvitationId, domainEvent.Phone, Map.Role(domainEvent.Role)));

    public Task Handle(LicenseExpiring domainEvent, CancellationToken cancellationToken) =>
        Publish(new LicenseExpiringIntegrationEvent(domainEvent.SellerId.Value, domainEvent.LicenseType, domainEvent.ValidUntil, domainEvent.NotifyAccountIds));

    public Task Handle(LicenseExpired domainEvent, CancellationToken cancellationToken) =>
        Publish(new LicenseExpiredIntegrationEvent(domainEvent.SellerId.Value, domainEvent.LicenseType, domainEvent.NotifyAccountIds));

    private Task Publish(Mawi.Market.SharedKernel.Events.IIntegrationEvent integrationEvent)
    {
        bus.Publish(integrationEvent);
        return Task.CompletedTask;
    }
}
