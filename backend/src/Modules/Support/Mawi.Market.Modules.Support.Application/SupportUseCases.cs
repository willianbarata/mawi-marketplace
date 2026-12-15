using System.Diagnostics.Metrics;
using System.Globalization;
using Microsoft.Extensions.Logging;
using Mawi.Market.Application.Abstractions;
using Mawi.Market.Application.Events;
using Mawi.Market.Application.Messaging;
using Mawi.Market.Modules.Audit.Contracts;
using Mawi.Market.Modules.Identity.Contracts;
using Mawi.Market.Modules.Ordering.Contracts;
using Mawi.Market.Modules.Payments.Contracts;
using Mawi.Market.Modules.Sellers.Contracts;
using Mawi.Market.Modules.Support.Contracts;
using Mawi.Market.Modules.Support.Domain;
using Mawi.Market.SharedKernel.Results;
using Mawi.Market.SharedKernel.Time;

namespace Mawi.Market.Modules.Support.Application;

public sealed class SupportOptions
{
    public const string Section = "Support";

    public int FirstResponseSlaHours { get; set; } = 4;

    public int SellerReplySlaHours { get; set; } = 48;

    public int OpenWindowDays { get; set; } = 7;
}

public interface ISupportStore
{
    Task<bool> HasActiveForOrderAsync(Guid orderId, CancellationToken cancellationToken);

    Task<SupportTicket?> GetOfAnyAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Chamado da loja do contexto (filtro global de vendedor).</summary>
    Task<SupportTicket?> GetSellerTicketAsync(Guid id, CancellationToken cancellationToken);

    Task<IReadOnlyList<SupportTicket>> ListByCustomerAsync(Guid customerId, Guid? orderId, CancellationToken cancellationToken);

    /// <summary>Chamados da loja do contexto (filtro global de vendedor).</summary>
    Task<IReadOnlyList<SupportTicket>> ListSellerTicketsAsync(TicketStatus? status, CancellationToken cancellationToken);

    Task<IReadOnlyList<SupportTicket>> ListAdminTicketsAsync(TicketStatus? status, Guid? sellerId, int take, CancellationToken cancellationToken);

    Task<IReadOnlyList<SupportTicket>> ListExpiredSellerReplyAsync(DateTimeOffset now, int take, CancellationToken cancellationToken);

    void Add(SupportTicket ticket);

    Task SaveChangesAsync(CancellationToken cancellationToken);
}

public sealed record TicketMessageDto(
    Guid Id,
    string AuthorRole,
    string AuthorLabel,
    string Body,
    bool Internal,
    DateTimeOffset SentAt);

public sealed record SupportTicketSummaryDto(
    Guid Id,
    Guid OrderId,
    int OrderNumber,
    Guid SellerId,
    string SellerName,
    string? CustomerFirstName,
    string Reason,
    string Status,
    string Resolution,
    long OrderTotalCents,
    long DisputedCents,
    bool DisputeFrozen,
    long RefundedCents,
    DateTimeOffset FirstResponseDueAt,
    DateTimeOffset SellerReplyDueAt,
    DateTimeOffset? SellerRepliedAt,
    bool SlaBreached,
    DateTimeOffset OpenedAt,
    DateTimeOffset? ResolvedAt);

public sealed record SupportTicketDto(
    Guid Id,
    Guid OrderId,
    int OrderNumber,
    Guid SellerId,
    string SellerName,
    string? CustomerFirstName,
    string PaymentMethod,
    string Reason,
    string Status,
    string Resolution,
    long OrderTotalCents,
    long DisputedCents,
    bool DisputeFrozen,
    long RefundedCents,
    Guid? LastRefundId,
    DateTimeOffset FirstResponseDueAt,
    DateTimeOffset? FirstRespondedAt,
    DateTimeOffset SellerReplyDueAt,
    DateTimeOffset? SellerRepliedAt,
    bool SlaBreached,
    DateTimeOffset OpenedAt,
    DateTimeOffset? ResolvedAt,
    string? ResolutionNote,
    IReadOnlyList<TicketMessageDto> Messages);

internal static class SupportMetrics
{
    public static readonly Meter Meter = new("Mawi.Market.Support");
    public static readonly Counter<long> TicketsOpened = Meter.CreateCounter<long>("mawi.support.tickets_opened");
    public static readonly Counter<long> RefundsIssued = Meter.CreateCounter<long>("mawi.support.refunds_issued");
    public static readonly Counter<long> SlaAutoResolutions = Meter.CreateCounter<long>("mawi.support.sla_auto_resolutions");
}

internal static class SupportMap
{
    private static readonly string[] SellerAllowedRoles =
    [
        SellerRoleNames.Owner,
        SellerRoleNames.Manager,
        SellerRoleNames.Attendant,
    ];

    public static bool CanSellerAccess(string? role) => role is not null && SellerAllowedRoles.Contains(role);

    public static string Status(TicketStatus status) => status switch
    {
        TicketStatus.Open => "open",
        TicketStatus.WaitingSeller => "waiting_seller",
        TicketStatus.WaitingCustomer => "waiting_customer",
        TicketStatus.Resolved => "resolved",
        _ => "closed",
    };

    public static TicketStatus? ParseStatus(string? raw) => raw?.Trim().ToLowerInvariant() switch
    {
        "open" => TicketStatus.Open,
        "waiting_seller" => TicketStatus.WaitingSeller,
        "waiting_customer" => TicketStatus.WaitingCustomer,
        "resolved" => TicketStatus.Resolved,
        "closed" => TicketStatus.Closed,
        _ => null,
    };

    public static string Resolution(TicketResolution r) => r switch
    {
        TicketResolution.FavorCustomer => "favor_customer",
        TicketResolution.FavorSeller => "favor_seller",
        TicketResolution.PartialRefund => "partial_refund",
        TicketResolution.SlaAutoFavorCustomer => "sla_auto_favor_customer",
        _ => "none",
    };

    public static TicketResolution? ParseResolution(string? raw) => raw?.Trim().ToLowerInvariant() switch
    {
        "favor_customer" => TicketResolution.FavorCustomer,
        "favor_seller" => TicketResolution.FavorSeller,
        "partial_refund" => TicketResolution.PartialRefund,
        "sla_auto_favor_customer" => TicketResolution.SlaAutoFavorCustomer,
        _ => null,
    };

    public static SupportTicketSummaryDto Summary(SupportTicket t, DateTimeOffset now) => new(
        t.Id,
        t.OrderId,
        t.OrderNumber,
        t.SellerId,
        t.SellerName,
        t.CustomerFirstName,
        t.Reason,
        Status(t.Status),
        Resolution(t.Resolution),
        t.OrderTotalCents,
        t.DisputedCents,
        t.DisputeFrozen,
        t.RefundedCents,
        t.FirstResponseDueAt,
        t.SellerReplyDueAt,
        t.SellerRepliedAt,
        t.IsSlaBreached(now),
        t.OpenedAt,
        t.ResolvedAt);

    public static SupportTicketDto Detail(SupportTicket t, DateTimeOffset now, bool includeInternal) => new(
        t.Id,
        t.OrderId,
        t.OrderNumber,
        t.SellerId,
        t.SellerName,
        t.CustomerFirstName,
        t.PaymentMethod,
        t.Reason,
        Status(t.Status),
        Resolution(t.Resolution),
        t.OrderTotalCents,
        t.DisputedCents,
        t.DisputeFrozen,
        t.RefundedCents,
        t.LastRefundId,
        t.FirstResponseDueAt,
        t.FirstRespondedAt,
        t.SellerReplyDueAt,
        t.SellerRepliedAt,
        t.IsSlaBreached(now),
        t.OpenedAt,
        t.ResolvedAt,
        t.ResolutionNote,
        t.Messages
            .Where(m => includeInternal || !m.Internal)
            .Select(m => new TicketMessageDto(m.Id, m.AuthorRole, m.AuthorLabel, m.Body, m.Internal, m.SentAt))
            .ToList());
}

// ---------- Consumidor ----------

public sealed record OpenSupportTicketCommand(Guid OrderId, string Reason, string Description, long? DisputedCents) : ICommand<SupportTicketDto>;

internal sealed class OpenSupportTicketHandler(
    ISupportStore store,
    IOrderSupport orders,
    IAccountDirectory accounts,
    ISellerContextSetter scope,
    IEventBus bus,
    ICurrentUser user,
    SupportOptions options,
    IClock clock) : ICommandHandler<OpenSupportTicketCommand, SupportTicketDto>
{
    public async Task<Result<SupportTicketDto>> Handle(OpenSupportTicketCommand request, CancellationToken cancellationToken)
    {
        var customerId = user.UserId!.Value;
        var order = await orders.GetForSupportAsync(request.OrderId, cancellationToken);
        if (order is null || order.CustomerId != customerId)
        {
            return SupportErrors.NotAllowed;
        }

        if (await store.HasActiveForOrderAsync(order.OrderId, cancellationToken))
        {
            return SupportErrors.AlreadyOpen;
        }

        var now = clock.UtcNow;
        var summary = (await accounts.GetSummariesAsync([customerId], cancellationToken)).FirstOrDefault();
        var created = SupportTicket.Open(
            order.SellerId,
            order.SellerName,
            order.OrderId,
            order.Number,
            customerId,
            summary?.Name,
            order.PaymentMethod,
            order.TotalCents,
            request.Reason,
            request.Description,
            request.DisputedCents ?? 0,
            order.DeliveredAt,
            options.OpenWindowDays,
            options.FirstResponseSlaHours,
            options.SellerReplySlaHours,
            now);
        if (created.IsFailure)
        {
            return created.Error;
        }

        var ticket = created.Value;
        scope.SetSeller(ticket.SellerId);
        store.Add(ticket);
        bus.Publish(new SupportTicketOpenedIntegrationEvent(ticket.Id, ticket.OrderId, ticket.SellerId, ticket.CustomerId, ticket.Reason));
        if (ticket.DisputeFrozen)
        {
            bus.Publish(new SupportDisputeOpenedIntegrationEvent(ticket.Id, ticket.OrderId, ticket.SellerId, ticket.DisputedCents));
        }

        await store.SaveChangesAsync(cancellationToken);
        SupportMetrics.TicketsOpened.Add(1, new KeyValuePair<string, object?>("reason", ticket.Reason));
        return SupportMap.Detail(ticket, now, includeInternal: false);
    }
}

public sealed record ListMySupportTicketsQuery(Guid? OrderId) : IQuery<IReadOnlyList<SupportTicketSummaryDto>>;

internal sealed class ListMySupportTicketsHandler(ISupportStore store, ICurrentUser user, IClock clock)
    : IQueryHandler<ListMySupportTicketsQuery, IReadOnlyList<SupportTicketSummaryDto>>
{
    public async Task<Result<IReadOnlyList<SupportTicketSummaryDto>>> Handle(ListMySupportTicketsQuery request, CancellationToken cancellationToken)
    {
        var now = clock.UtcNow;
        var list = await store.ListByCustomerAsync(user.UserId!.Value, request.OrderId, cancellationToken);
        return list.Select(t => SupportMap.Summary(t, now)).ToList();
    }
}

public sealed record GetMySupportTicketQuery(Guid TicketId) : IQuery<SupportTicketDto>;

internal sealed class GetMySupportTicketHandler(ISupportStore store, ICurrentUser user, IClock clock)
    : IQueryHandler<GetMySupportTicketQuery, SupportTicketDto>
{
    public async Task<Result<SupportTicketDto>> Handle(GetMySupportTicketQuery request, CancellationToken cancellationToken)
    {
        var ticket = await store.GetOfAnyAsync(request.TicketId, cancellationToken);
        if (ticket is null || ticket.CustomerId != user.UserId!.Value)
        {
            return SupportErrors.NotFound;
        }

        return SupportMap.Detail(ticket, clock.UtcNow, includeInternal: false);
    }
}

public sealed record PostCustomerTicketMessageCommand(Guid TicketId, string Body) : ICommand<SupportTicketDto>;

internal sealed class PostCustomerTicketMessageHandler(ISupportStore store, ISellerContextSetter scope, ICurrentUser user, IClock clock)
    : ICommandHandler<PostCustomerTicketMessageCommand, SupportTicketDto>
{
    public async Task<Result<SupportTicketDto>> Handle(PostCustomerTicketMessageCommand request, CancellationToken cancellationToken)
    {
        var customerId = user.UserId!.Value;
        var ticket = await store.GetOfAnyAsync(request.TicketId, cancellationToken);
        if (ticket is null || ticket.CustomerId != customerId)
        {
            return SupportErrors.NotFound;
        }

        var now = clock.UtcNow;
        var added = ticket.AddMessage(customerId, "customer", ticket.CustomerFirstName ?? "Consumidor", request.Body, isInternal: false, now);
        if (added.IsFailure)
        {
            return added.Error;
        }

        scope.SetSeller(ticket.SellerId);
        await store.SaveChangesAsync(cancellationToken);
        return SupportMap.Detail(ticket, now, includeInternal: false);
    }
}

// ---------- Loja (Portal do Parceiro) ----------

public sealed record ListSellerSupportTicketsQuery(string? Status) : IQuery<IReadOnlyList<SupportTicketSummaryDto>>;

internal sealed class ListSellerSupportTicketsHandler(
    ISupportStore store,
    ISellerDirectory sellers,
    ISellerContext context,
    ICurrentUser user,
    IClock clock) : IQueryHandler<ListSellerSupportTicketsQuery, IReadOnlyList<SupportTicketSummaryDto>>
{
    public async Task<Result<IReadOnlyList<SupportTicketSummaryDto>>> Handle(ListSellerSupportTicketsQuery request, CancellationToken cancellationToken)
    {
        var sellerId = context.RequireSellerId();
        var role = await sellers.GetRoleAsync(sellerId, user.UserId!.Value, cancellationToken);
        if (!SupportMap.CanSellerAccess(role))
        {
            return SupportErrors.RoleForbidden;
        }

        TicketStatus? filter = null;
        if (!string.IsNullOrWhiteSpace(request.Status))
        {
            filter = SupportMap.ParseStatus(request.Status);
            if (filter is null)
            {
                return Error.Validation("support.invalid_status", "Status de chamado inválido.");
            }
        }

        var now = clock.UtcNow;
        var list = await store.ListSellerTicketsAsync(filter, cancellationToken);
        return list.Select(t => SupportMap.Summary(t, now)).ToList();
    }
}

public sealed record GetSellerSupportTicketQuery(Guid TicketId) : IQuery<SupportTicketDto>;

internal sealed class GetSellerSupportTicketHandler(
    ISupportStore store,
    ISellerDirectory sellers,
    ISellerContext context,
    ICurrentUser user,
    IClock clock) : IQueryHandler<GetSellerSupportTicketQuery, SupportTicketDto>
{
    public async Task<Result<SupportTicketDto>> Handle(GetSellerSupportTicketQuery request, CancellationToken cancellationToken)
    {
        var sellerId = context.RequireSellerId();
        var role = await sellers.GetRoleAsync(sellerId, user.UserId!.Value, cancellationToken);
        if (!SupportMap.CanSellerAccess(role))
        {
            return SupportErrors.RoleForbidden;
        }

        var ticket = await store.GetSellerTicketAsync(request.TicketId, cancellationToken);
        return ticket is null ? SupportErrors.NotFound : SupportMap.Detail(ticket, clock.UtcNow, includeInternal: false);
    }
}

public sealed record PostSellerTicketMessageCommand(Guid TicketId, string Body) : ICommand<SupportTicketDto>;

internal sealed class PostSellerTicketMessageHandler(
    ISupportStore store,
    ISellerDirectory sellers,
    ISellerContext context,
    ICurrentUser user,
    IClock clock) : ICommandHandler<PostSellerTicketMessageCommand, SupportTicketDto>
{
    public async Task<Result<SupportTicketDto>> Handle(PostSellerTicketMessageCommand request, CancellationToken cancellationToken)
    {
        var sellerId = context.RequireSellerId();
        var accountId = user.UserId!.Value;
        var role = await sellers.GetRoleAsync(sellerId, accountId, cancellationToken);
        if (!SupportMap.CanSellerAccess(role))
        {
            return SupportErrors.RoleForbidden;
        }

        var ticket = await store.GetSellerTicketAsync(request.TicketId, cancellationToken);
        if (ticket is null)
        {
            return SupportErrors.NotFound;
        }

        var now = clock.UtcNow;
        var added = ticket.AddMessage(accountId, "seller", ticket.SellerName, request.Body, isInternal: false, now);
        if (added.IsFailure)
        {
            return added.Error;
        }

        await store.SaveChangesAsync(cancellationToken);
        return SupportMap.Detail(ticket, now, includeInternal: false);
    }
}

// ---------- Backoffice ----------

public sealed record ListAdminSupportTicketsQuery(string? Status, Guid? SellerId, bool BreachedOnly = false) : IQuery<IReadOnlyList<SupportTicketSummaryDto>>;

internal sealed class ListAdminSupportTicketsHandler(ISupportStore store, IClock clock)
    : IQueryHandler<ListAdminSupportTicketsQuery, IReadOnlyList<SupportTicketSummaryDto>>
{
    public async Task<Result<IReadOnlyList<SupportTicketSummaryDto>>> Handle(ListAdminSupportTicketsQuery request, CancellationToken cancellationToken)
    {
        TicketStatus? filter = null;
        if (!string.IsNullOrWhiteSpace(request.Status))
        {
            filter = SupportMap.ParseStatus(request.Status);
            if (filter is null)
            {
                return Error.Validation("support.invalid_status", "Status de chamado inválido.");
            }
        }

        var now = clock.UtcNow;
        var list = await store.ListAdminTicketsAsync(filter, request.SellerId, 100, cancellationToken);
        var projected = list.Select(t => SupportMap.Summary(t, now));
        if (request.BreachedOnly)
        {
            projected = projected.Where(s => s.SlaBreached);
        }

        return projected
            .OrderByDescending(s => s.SlaBreached)
            .ThenBy(s => s.FirstResponseDueAt)
            .ToList();
    }
}

public sealed record GetAdminSupportTicketQuery(Guid TicketId) : IQuery<SupportTicketDto>;

internal sealed class GetAdminSupportTicketHandler(ISupportStore store, IClock clock)
    : IQueryHandler<GetAdminSupportTicketQuery, SupportTicketDto>
{
    public async Task<Result<SupportTicketDto>> Handle(GetAdminSupportTicketQuery request, CancellationToken cancellationToken)
    {
        var ticket = await store.GetOfAnyAsync(request.TicketId, cancellationToken);
        return ticket is null ? SupportErrors.NotFound : SupportMap.Detail(ticket, clock.UtcNow, includeInternal: true);
    }
}

public sealed record PostAdminTicketMessageCommand(Guid TicketId, string Body, bool Internal = false) : ICommand<SupportTicketDto>;

internal sealed class PostAdminTicketMessageHandler(ISupportStore store, ISellerContextSetter scope, ICurrentUser user, IClock clock)
    : ICommandHandler<PostAdminTicketMessageCommand, SupportTicketDto>
{
    public async Task<Result<SupportTicketDto>> Handle(PostAdminTicketMessageCommand request, CancellationToken cancellationToken)
    {
        var ticket = await store.GetOfAnyAsync(request.TicketId, cancellationToken);
        if (ticket is null)
        {
            return SupportErrors.NotFound;
        }

        var now = clock.UtcNow;
        var added = ticket.AddMessage(user.UserId!.Value, "operator", "Suporte MAWI", request.Body, request.Internal, now);
        if (added.IsFailure)
        {
            return added.Error;
        }

        scope.SetSeller(ticket.SellerId);
        await store.SaveChangesAsync(cancellationToken);
        return SupportMap.Detail(ticket, now, includeInternal: true);
    }
}

public sealed record RefundSupportTicketCommand(Guid TicketId, long AmountCents, string Reason, bool CloseTicket = false) : ICommand<SupportTicketDto>;

internal sealed class RefundSupportTicketHandler(
    ISupportStore store,
    IPaymentRefunds paymentRefunds,
    ISellerContextSetter scope,
    IEventBus bus,
    IAuditTrail audit,
    ICurrentUser user,
    IClock clock) : ICommandHandler<RefundSupportTicketCommand, SupportTicketDto>
{
    public async Task<Result<SupportTicketDto>> Handle(RefundSupportTicketCommand request, CancellationToken cancellationToken)
    {
        var ticket = await store.GetOfAnyAsync(request.TicketId, cancellationToken);
        if (ticket is null)
        {
            return SupportErrors.NotFound;
        }

        var valid = ticket.ValidateRefund(request.AmountCents, request.Reason);
        if (valid.IsFailure)
        {
            return valid.Error;
        }

        Guid? refundId = null;
        if (ticket.IsOnlinePayment)
        {
            var refunded = await paymentRefunds.RefundForSupportAsync(ticket.OrderId, request.AmountCents, request.Reason.Trim(), cancellationToken);
            if (refunded.IsFailure)
            {
                return refunded.Error;
            }

            refundId = refunded.Value.RefundId;
        }

        var now = clock.UtcNow;
        var actorId = user.UserId!.Value;
        scope.SetSeller(ticket.SellerId);
        ticket.RecordRefund(refundId, request.AmountCents, request.Reason, actorId, now);

        var wasFrozen = ticket.DisputeFrozen;
        if (request.CloseTicket)
        {
            var resolution = ticket.RefundedCents >= ticket.OrderTotalCents ? TicketResolution.FavorCustomer : TicketResolution.PartialRefund;
            ticket.Resolve(resolution, request.Reason, actorId, now);
            if (wasFrozen)
            {
                bus.Publish(new SupportDisputeResolvedIntegrationEvent(ticket.Id, ticket.OrderId, ticket.SellerId, SupportMap.Resolution(ticket.Resolution), ticket.RefundedCents));
            }
        }

        audit.Record(new AuditChange(
            ticket.SellerId,
            "support_ticket",
            ticket.Id,
            "support.refund_approved",
            After: new Dictionary<string, string?>
            {
                ["orderId"] = ticket.OrderId.ToString(),
                ["amountCents"] = request.AmountCents.ToString(CultureInfo.InvariantCulture),
                ["refundId"] = refundId?.ToString(),
                ["reason"] = request.Reason.Trim(),
                ["closed"] = request.CloseTicket.ToString(),
            }));

        await store.SaveChangesAsync(cancellationToken);
        SupportMetrics.RefundsIssued.Add(1, new KeyValuePair<string, object?>("method", ticket.PaymentMethod));
        return SupportMap.Detail(ticket, now, includeInternal: true);
    }
}

public sealed record ResolveSupportTicketCommand(Guid TicketId, string Resolution, string? Note) : ICommand<SupportTicketDto>;

internal sealed class ResolveSupportTicketHandler(
    ISupportStore store,
    ISellerContextSetter scope,
    IEventBus bus,
    IAuditTrail audit,
    ICurrentUser user,
    IClock clock) : ICommandHandler<ResolveSupportTicketCommand, SupportTicketDto>
{
    public async Task<Result<SupportTicketDto>> Handle(ResolveSupportTicketCommand request, CancellationToken cancellationToken)
    {
        if (SupportMap.ParseResolution(request.Resolution) is not { } resolution)
        {
            return SupportErrors.InvalidResolution;
        }

        var ticket = await store.GetOfAnyAsync(request.TicketId, cancellationToken);
        if (ticket is null)
        {
            return SupportErrors.NotFound;
        }

        var now = clock.UtcNow;
        var wasFrozen = ticket.DisputeFrozen;
        var resolved = ticket.Resolve(resolution, request.Note, user.UserId!.Value, now);
        if (resolved.IsFailure)
        {
            return resolved.Error;
        }

        scope.SetSeller(ticket.SellerId);
        if (wasFrozen)
        {
            bus.Publish(new SupportDisputeResolvedIntegrationEvent(ticket.Id, ticket.OrderId, ticket.SellerId, SupportMap.Resolution(ticket.Resolution), ticket.RefundedCents));
        }

        audit.Record(new AuditChange(
            ticket.SellerId,
            "support_ticket",
            ticket.Id,
            "support.ticket_resolved",
            After: new Dictionary<string, string?>
            {
                ["resolution"] = SupportMap.Resolution(resolution),
                ["note"] = ticket.ResolutionNote,
            }));

        await store.SaveChangesAsync(cancellationToken);
        return SupportMap.Detail(ticket, now, includeInternal: true);
    }
}

// ---------- Rotina de SLA 48h (RN-SUP-02) ----------

public sealed record ProcessSupportSlaCommand : ICommand<int>;

internal sealed class ProcessSupportSlaHandler(
    ISupportStore store,
    IPaymentRefunds paymentRefunds,
    ISellerContextSetter scope,
    IEventBus bus,
    IAuditTrail audit,
    IClock clock,
    ILogger<ProcessSupportSlaHandler> logger) : ICommandHandler<ProcessSupportSlaCommand, int>
{
    public async Task<Result<int>> Handle(ProcessSupportSlaCommand request, CancellationToken cancellationToken)
    {
        var now = clock.UtcNow;
        var expired = await store.ListExpiredSellerReplyAsync(now, 100, cancellationToken);
        var resolvedCount = 0;

        foreach (var ticket in expired)
        {
            if (!ticket.IsSellerDeadlineExpired(now))
            {
                continue;
            }

            var targetRefund = ticket.DisputedCents > 0 ? ticket.DisputedCents : ticket.OrderTotalCents;
            var remaining = Math.Max(0, targetRefund - ticket.RefundedCents);
            Guid? refundId = null;

            if (ticket.IsOnlinePayment && remaining > 0)
            {
                var refunded = await paymentRefunds.RefundForSupportAsync(
                    ticket.OrderId,
                    remaining,
                    "Sem resposta da loja em 48 h (RN-SUP-02)",
                    cancellationToken);
                if (refunded.IsSuccess)
                {
                    refundId = refunded.Value.RefundId;
                    ticket.RecordRefund(refundId, refunded.Value.AmountCents, "Sem resposta da loja em 48 h (RN-SUP-02)", actorId: null, now);
                }
                else
                {
                    logger.LogWarning("Falha ao estornar pedido {OrderId} no SLA 48h do chamado {TicketId}: {Code}", ticket.OrderId, ticket.Id, refunded.Error.Code);
                }
            }

            var wasFrozen = ticket.DisputeFrozen;
            var resolved = ticket.Resolve(TicketResolution.SlaAutoFavorCustomer, "Loja não respondeu em 48 h; decidido a favor do consumidor (RN-SUP-02).", resolvedBy: null, now);
            if (resolved.IsFailure)
            {
                continue;
            }

            scope.SetSeller(ticket.SellerId);
            if (wasFrozen)
            {
                bus.Publish(new SupportDisputeResolvedIntegrationEvent(ticket.Id, ticket.OrderId, ticket.SellerId, SupportMap.Resolution(ticket.Resolution), ticket.RefundedCents));
            }

            audit.Record(new AuditChange(
                ticket.SellerId,
                "support_ticket",
                ticket.Id,
                "support.sla_auto_resolved",
                After: new Dictionary<string, string?>
                {
                    ["refundId"] = refundId?.ToString(),
                    ["refundedCents"] = ticket.RefundedCents.ToString(CultureInfo.InvariantCulture),
                }));

            await store.SaveChangesAsync(cancellationToken);
            SupportMetrics.SlaAutoResolutions.Add(1);
            resolvedCount++;
        }

        scope.Clear();
        return resolvedCount;
    }
}
