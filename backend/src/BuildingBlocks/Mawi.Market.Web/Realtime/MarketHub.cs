using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Mawi.Market.Application.Abstractions;
using Mawi.Market.SharedKernel.Time;
using Mawi.Market.Web.Auth;

namespace Mawi.Market.Web.Realtime;

internal static class RealtimeMetrics
{
    private static readonly Meter Meter = new("Mawi.Market.Realtime");
    public static readonly UpDownCounter<long> ActiveConnections = Meter.CreateUpDownCounter<long>("realtime.connections.active");
    public static readonly Counter<long> EventsPublished = Meter.CreateCounter<long>("realtime.events.published");
    public static readonly Histogram<double> EventLatencyMs = Meter.CreateHistogram<double>("realtime.event.latency_ms", "ms");
}

/// <summary>
/// Hub SignalR autenticado (SPEC-RT-001 RN-RT-01/02).
/// Os grupos são sempre validados no servidor a partir do token e das permissões REST equivalentes.
/// </summary>
[Authorize]
public sealed class MarketHub(IRealtimeGroupAuthorizer authorizer, IChatGroupAuthorizer? chatAuthorizer = null) : Hub
{
    public const string Path = "/hubs/market";

    public override async Task OnConnectedAsync()
    {
        if (CurrentAccountId() is not { } accountId)
        {
            Context.Abort();
            return;
        }

        RealtimeMetrics.ActiveConnections.Add(1);
        await Groups.AddToGroupAsync(Context.ConnectionId, RealtimeGroups.Courier(accountId), Context.ConnectionAborted);
        await base.OnConnectedAsync();
    }

    public override Task OnDisconnectedAsync(Exception? exception)
    {
        if (CurrentAccountId() is not null)
        {
            RealtimeMetrics.ActiveConnections.Add(-1);
        }

        return base.OnDisconnectedAsync(exception);
    }

    public async Task JoinSeller(Guid sellerId)
    {
        var accountId = RequireAccountId();
        if (!await authorizer.CanJoinSellerAsync(accountId, sellerId, Context.ConnectionAborted))
        {
            throw new HubException("realtime.forbidden");
        }

        await Groups.AddToGroupAsync(Context.ConnectionId, RealtimeGroups.Seller(sellerId), Context.ConnectionAborted);
    }

    public Task LeaveSeller(Guid sellerId) =>
        Groups.RemoveFromGroupAsync(Context.ConnectionId, RealtimeGroups.Seller(sellerId), Context.ConnectionAborted);

    public async Task JoinOrder(Guid orderId)
    {
        var accountId = RequireAccountId();
        if (!await authorizer.CanJoinOrderAsync(accountId, orderId, Context.ConnectionAborted))
        {
            throw new HubException("realtime.forbidden");
        }

        await Groups.AddToGroupAsync(Context.ConnectionId, RealtimeGroups.Order(orderId), Context.ConnectionAborted);
    }

    public Task LeaveOrder(Guid orderId) =>
        Groups.RemoveFromGroupAsync(Context.ConnectionId, RealtimeGroups.Order(orderId), Context.ConnectionAborted);

    public async Task JoinChat(Guid conversationId)
    {
        var accountId = RequireAccountId();
        if (chatAuthorizer is null || !await chatAuthorizer.CanJoinChatAsync(accountId, conversationId, Context.ConnectionAborted))
        {
            throw new HubException("realtime.forbidden");
        }

        await Groups.AddToGroupAsync(Context.ConnectionId, RealtimeGroups.Chat(conversationId), Context.ConnectionAborted);
    }

    public Task LeaveChat(Guid conversationId) =>
        Groups.RemoveFromGroupAsync(Context.ConnectionId, RealtimeGroups.Chat(conversationId), Context.ConnectionAborted);

    private Guid? CurrentAccountId() =>
        Guid.TryParse(Context.User?.FindFirst(MawiClaims.UserId)?.Value, out var id) ? id : null;

    private Guid RequireAccountId() =>
        CurrentAccountId() ?? throw new HubException("realtime.unauthorized");
}

internal sealed class SignalRRealtimePublisher(IHubContext<MarketHub> hub, IClock clock) : IRealtimePublisher
{
    private static readonly TimeSpan PositionMinInterval = TimeSpan.FromSeconds(5);
    private readonly ConcurrentDictionary<Guid, DateTimeOffset> _lastPositionSent = new();

    public async Task PublishAsync(string group, string eventName, object payload, DateTimeOffset? occurredAt = null, CancellationToken cancellationToken = default)
    {
        await hub.Clients.Group(group).SendAsync(eventName, payload, cancellationToken);
        RealtimeMetrics.EventsPublished.Add(1, new KeyValuePair<string, object?>("event", eventName));
        if (occurredAt is { } ts)
        {
            var latency = (clock.UtcNow - ts).TotalMilliseconds;
            if (latency >= 0)
            {
                RealtimeMetrics.EventLatencyMs.Record(latency, new KeyValuePair<string, object?>("event", eventName));
            }
        }
    }

    public async Task PublishPositionAsync(Guid orderId, double latitude, double longitude, DateTimeOffset at, CancellationToken cancellationToken = default)
    {
        // RN-RT-06: posição do entregador vai ao grupo do pedido no máximo a cada 5 s.
        while (true)
        {
            if (_lastPositionSent.TryGetValue(orderId, out var last))
            {
                if (at - last < PositionMinInterval)
                {
                    return;
                }

                if (_lastPositionSent.TryUpdate(orderId, at, last))
                {
                    break;
                }
            }
            else if (_lastPositionSent.TryAdd(orderId, at))
            {
                break;
            }
        }

        await PublishAsync(
            RealtimeGroups.Order(orderId),
            RealtimeEvents.DeliveryPosition,
            new { orderId, latitude, longitude, at },
            at,
            cancellationToken);
    }

    public void ClearPositionThrottle(Guid orderId) => _lastPositionSent.TryRemove(orderId, out _);
}
