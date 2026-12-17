using Mawi.Market.Application.Abstractions;
using Mawi.Market.Application.Events;
using Mawi.Market.Application.Messaging;
using Mawi.Market.Modules.Couriers.Contracts;
using Mawi.Market.Modules.Delivery.Contracts;
using Mawi.Market.Modules.Delivery.Domain;
using Mawi.Market.Modules.Geo.Contracts;
using Mawi.Market.Modules.Ordering.Contracts;
using Mawi.Market.Modules.Sellers.Contracts;
using Mawi.Market.SharedKernel.Results;
using Mawi.Market.SharedKernel.Time;

namespace Mawi.Market.Modules.Delivery.Application;

public sealed class DeliveryDispatchOptions
{
    public const string Section = "DeliveryDispatch";

    public int OfferTimeoutSeconds { get; set; } = 30;

    public int NoCourierTimeoutMinutes { get; set; } = 10;
}

public interface INetworkDispatchStore
{
    Task<CityNetworkTariff?> GetTariffAsync(string city, string state, CancellationToken cancellationToken);

    Task<DispatchJob?> GetJobByOrderAsync(Guid orderId, CancellationToken cancellationToken);

    Task<DispatchJob?> GetJobWithOffersAsync(Guid jobId, CancellationToken cancellationToken);

    Task<DispatchOffer?> GetOfferWithJobAsync(Guid offerId, CancellationToken cancellationToken);

    Task<DispatchOffer?> GetCurrentPendingOfferForCourierAsync(Guid courierAccountId, CancellationToken cancellationToken);

    Task<IReadOnlyList<DispatchJob>> ListSearchingJobsWithOffersAsync(CancellationToken cancellationToken);

    Task<IReadOnlySet<Guid>> GetBusyCourierAccountIdsAsync(IReadOnlyCollection<Guid> candidateAccountIds, CancellationToken cancellationToken);

    Task<bool> HasActiveDeliveryAsync(Guid courierAccountId, CancellationToken cancellationToken);

    Task<Domain.Delivery?> GetActiveNetworkDeliveryForCourierAsync(Guid courierAccountId, CancellationToken cancellationToken);

    Task<IReadOnlyList<Domain.Delivery>> ListCompletedNetworkDeliveriesForCourierAsync(Guid courierAccountId, int limit, CancellationToken cancellationToken);

    void AddJob(DispatchJob job);

    void AddOffer(DispatchOffer offer);

    Task SaveChangesAsync(CancellationToken cancellationToken);
}

// ---------- DTOs ----------

public sealed record DispatchRulesDto(
    double WeightProximity,
    double WeightRating,
    double WeightAcceptanceRate,
    double WeightVehicleFit,
    int OfferTimeoutSeconds,
    int NoCourierTimeoutMinutes,
    int DefaultCourierSharePercent,
    int MaxCodeAttempts,
    string DeclinePolicy);

public sealed record DispatchJobDto(
    Guid Id,
    Guid OrderId,
    int OrderNumber,
    string Status,
    string DestinationDistrict,
    double EstimatedDistanceKm,
    long DeliveryFeeCents,
    long CourierPayoutCents,
    long PlatformMarginCents,
    Guid? AssignedCourierAccountId,
    Guid? AssignedDeliveryId,
    int OffersSentCount,
    DateTimeOffset CreatedAt,
    DateTimeOffset TimeoutAt);

/// <summary>Oferta transparente antes do aceite (RN-LOG-01): coleta, bairro de destino, distância e ganho — nunca rua/telefone.</summary>
public sealed record NetworkOfferDto(
    Guid OfferId,
    Guid DispatchJobId,
    int OrderNumber,
    string PickupStoreName,
    string PickupAddress,
    string DestinationDistrict,
    double EstimatedDistanceKm,
    double DistanceToPickupKm,
    long CourierPayoutCents,
    string Status,
    DateTimeOffset OfferedAt,
    DateTimeOffset ExpiresAt);

/// <summary>Entrega ativa na Rede MAWI (endereço completo visível apenas durante a corrida ativa).</summary>
public sealed record ActiveNetworkDeliveryDto(
    Guid DeliveryId,
    Guid OrderId,
    int OrderNumber,
    string Status,
    string PickupStoreName,
    string PickupAddress,
    string DestinationAddress,
    string? DestinationReference,
    string DestinationDistrict,
    double DestinationLatitude,
    double DestinationLongitude,
    string? CustomerName,
    string? CustomerPhone,
    long CourierPayoutCents,
    double EstimatedDistanceKm,
    bool RequiresCode,
    bool CodeLocked,
    int CodeAttemptsLeft,
    bool HasProofPhoto,
    DateTimeOffset AssignedAt,
    DateTimeOffset? PickedUpAt);

/// <summary>Histórico anonimizado do entregador (RN-LOG-04, CA-LOG-02): apenas bairro e ganho, nunca rua nem telefone.</summary>
public sealed record NetworkDeliveryHistoryItemDto(
    Guid DeliveryId,
    int OrderNumber,
    string DestinationDistrict,
    string DestinationCity,
    string DestinationState,
    double EstimatedDistanceKm,
    long CourierPayoutCents,
    bool ConfirmedWithCode,
    DateTimeOffset AssignedAt,
    DateTimeOffset? PickedUpAt,
    DateTimeOffset? DeliveredAt);

public sealed record ProcessDispatchTimeoutsResultDto(int ExpiredOffers, int ReofferedJobs, int NoCourierJobs);

internal static class NetworkDispatchMap
{
    public static string JobStatus(DispatchJobStatus s) => s switch
    {
        DispatchJobStatus.Searching => "searching",
        DispatchJobStatus.Assigned => "assigned",
        DispatchJobStatus.NoCourierFound => "no_courier_found",
        DispatchJobStatus.Cancelled => "cancelled",
        DispatchJobStatus.FallbackOwnStore => "fallback_own_store",
        _ => "searching",
    };

    public static string OfferStatus(DispatchOfferStatus s) => s switch
    {
        DispatchOfferStatus.Pending => "pending",
        DispatchOfferStatus.Accepted => "accepted",
        DispatchOfferStatus.Declined => "declined",
        DispatchOfferStatus.Expired => "expired",
        _ => "pending",
    };

    public static DispatchJobDto Job(DispatchJob j) => new(
        j.Id,
        j.OrderId,
        j.OrderNumber,
        JobStatus(j.Status),
        j.DestinationDistrict,
        j.EstimatedDistanceKm,
        j.DeliveryFeeCents,
        j.CourierPayoutCents,
        j.PlatformMarginCents,
        j.AssignedCourierAccountId,
        j.AssignedDeliveryId,
        j.Offers.Count,
        j.CreatedAt,
        j.TimeoutAt);

    public static NetworkOfferDto Offer(DispatchOffer o, DispatchJob j) => new(
        o.Id,
        j.Id,
        j.OrderNumber,
        j.PickupStoreName,
        j.PickupAddress,
        j.DestinationDistrict,
        j.EstimatedDistanceKm,
        o.DistanceToPickupKm,
        o.CourierPayoutCents,
        OfferStatus(o.Status),
        o.OfferedAt,
        o.ExpiresAt);

    public static ActiveNetworkDeliveryDto Active(Domain.Delivery d, OrderForDelivery o) => new(
        d.Id,
        d.OrderId,
        o.Number,
        DeliveryMap.Status(d.Status),
        d.PickupStoreName ?? string.Empty,
        d.PickupAddress ?? string.Empty,
        o.AddressText,
        o.AddressReference,
        d.DestinationDistrict ?? DispatchScorer.ExtractDistrict(o.AddressText),
        o.Latitude,
        o.Longitude,
        o.CustomerName,
        o.CustomerPhone,
        d.CourierPayoutCents,
        d.EstimatedDistanceKm ?? 0,
        o.DeliveryCode is not null,
        d.CodeLocked,
        Math.Max(0, d.MaxAttemptsForMode - d.CodeAttempts),
        d.ProofPhotoKey is not null,
        d.AssignedAt,
        d.PickedUpAt);

    public static bool IsGlpOrder(OrderForDelivery order) =>
        order.Lines.Any(l =>
            !l.Removed && (
                DeliveryMap.IsCylinder(l.Attributes)
                || l.Attributes.ContainsKey("glp")
                || l.Name.Contains("glp", StringComparison.OrdinalIgnoreCase)
                || l.Name.Contains("gás p13", StringComparison.OrdinalIgnoreCase)
                || l.Name.Contains("gas p13", StringComparison.OrdinalIgnoreCase)
                || l.Name.Contains("botijão", StringComparison.OrdinalIgnoreCase)
                || l.Name.Contains("botijao", StringComparison.OrdinalIgnoreCase)));

    public static bool MatchesPickupCode(int orderNumber, string? suppliedCode)
    {
        if (string.IsNullOrWhiteSpace(suppliedCode))
        {
            return false;
        }

        var clean = suppliedCode.Trim().TrimStart('#');
        return int.TryParse(clean, out var parsed) && parsed == orderNumber;
    }
}

/// <summary>Motor interno de seleção sequencial de entregadores (RN-LOG-01/02/05).</summary>
internal sealed class DispatchEngine(
    INetworkDispatchStore dispatchStore,
    ICourierDirectory couriers,
    IRealtimePublisher realtime,
    DeliveryDispatchOptions options)
{
    public async Task<DispatchOffer?> TryOfferNextAsync(DispatchJob job, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (job.Status != DispatchJobStatus.Searching)
        {
            return null;
        }

        if (now >= job.TimeoutAt)
        {
            job.MarkNoCourierFound(now);
            await NotifyNoCourierAsync(job, now, cancellationToken);
            return null;
        }

        var vehicles = job.RequiresLargeVehicle ? new[] { "car" } : null;
        var candidates = await couriers.ListEligibleOnlineAsync(job.City, job.State, vehicles, cancellationToken);

        var alreadyOffered = job.Offers.Select(o => o.CourierAccountId).ToHashSet();
        var eligible = candidates.Where(c => !alreadyOffered.Contains(c.AccountId)).ToList();

        if (eligible.Count > 0)
        {
            var busy = await dispatchStore.GetBusyCourierAccountIdsAsync(eligible.Select(c => c.AccountId).ToList(), cancellationToken);
            eligible = eligible.Where(c => !busy.Contains(c.AccountId)).ToList();
        }

        if (eligible.Count == 0)
        {
            job.MarkNoCourierFound(now);
            await NotifyNoCourierAsync(job, now, cancellationToken);
            return null;
        }

        var ranked = eligible
            .Select(c =>
            {
                var dist = (c.Latitude is { } lat && c.Longitude is { } lng)
                    ? DispatchScorer.HaversineKm(lat, lng, job.PickupLatitude, job.PickupLongitude)
                    : 2.0;
                var score = DispatchScorer.Score(dist, c.RatingAverage, c.AcceptanceRate, c.VehicleType, job.RequiresLargeVehicle);
                return (Candidate: c, DistanceKm: dist, Score: score);
            })
            .OrderByDescending(x => x.Score)
            .ThenBy(x => x.Candidate.AccountId)
            .First();

        var offer = job.AddOffer(ranked.Candidate.AccountId, ranked.Score, ranked.DistanceKm, options.OfferTimeoutSeconds, now);
        dispatchStore.AddOffer(offer);

        await realtime.PublishAsync(
            RealtimeGroups.Courier(ranked.Candidate.AccountId),
            RealtimeEvents.CourierOfferReceived,
            new
            {
                offerId = offer.Id,
                dispatchJobId = job.Id,
                orderNumber = job.OrderNumber,
                pickupStoreName = job.PickupStoreName,
                destinationDistrict = job.DestinationDistrict,
                estimatedDistanceKm = job.EstimatedDistanceKm,
                courierPayoutCents = offer.CourierPayoutCents,
                expiresAt = offer.ExpiresAt,
            },
            now,
            cancellationToken);

        return offer;
    }

    private Task NotifyNoCourierAsync(DispatchJob job, DateTimeOffset now, CancellationToken cancellationToken) =>
        realtime.PublishAsync(
            RealtimeGroups.Seller(job.SellerId),
            RealtimeEvents.DispatchNoCourierFound,
            new { dispatchJobId = job.Id, orderId = job.OrderId, orderNumber = job.OrderNumber },
            now,
            cancellationToken);
}

// ---------- Regras públicas ----------

public sealed record GetDispatchRulesQuery : IQuery<DispatchRulesDto>;

internal sealed class GetDispatchRulesHandler(DeliveryDispatchOptions options) : IQueryHandler<GetDispatchRulesQuery, DispatchRulesDto>
{
    public Task<Result<DispatchRulesDto>> Handle(GetDispatchRulesQuery request, CancellationToken cancellationToken) =>
        Task.FromResult(Result.Success(new DispatchRulesDto(
            DispatchScorer.WeightProximity,
            DispatchScorer.WeightRating,
            DispatchScorer.WeightAcceptanceRate,
            DispatchScorer.WeightVehicleFit,
            options.OfferTimeoutSeconds,
            options.NoCourierTimeoutMinutes,
            CityNetworkTariff.DefaultCourierShareBps / 100,
            3,
            "Recusar ou ignorar uma oferta nunca gera punição, suspensão ou bloqueio; a oferta passa ao próximo entregador da fila.")));
}

// ---------- Fluxos da loja ----------

public sealed record RequestNetworkDispatchCommand(Guid OrderId, bool RequiresLargeVehicle = false) : ICommand<DispatchJobDto>;

internal sealed class RequestNetworkDispatchHandler(
    IDeliveryStore deliveryStore,
    INetworkDispatchStore dispatchStore,
    DispatchEngine engine,
    IOrderDeliveries orders,
    ISellerDirectory sellers,
    IGeoSearchSource geo,
    ISellerContext sellerContext,
    ICurrentUser user,
    DeliveryDispatchOptions options,
    IClock clock) : ICommandHandler<RequestNetworkDispatchCommand, DispatchJobDto>
{
    public async Task<Result<DispatchJobDto>> Handle(RequestNetworkDispatchCommand request, CancellationToken cancellationToken)
    {
        var sellerId = sellerContext.RequireSellerId();
        if (await sellers.GetRoleAsync(sellerId, user.UserId!.Value, cancellationToken) is not (SellerRoleNames.Owner or SellerRoleNames.Manager or SellerRoleNames.Attendant))
        {
            return Error.Forbidden("delivery.role_forbidden", "Seu papel na loja não permite solicitar entregadores.");
        }

        var order = await orders.GetAsync(request.OrderId, cancellationToken);
        if (order is null || order.SellerId != sellerId)
        {
            return DeliveryErrors.NotFound;
        }

        if (order.Status is not (OrderStatuses.Accepted or OrderStatuses.Preparing or OrderStatuses.Ready))
        {
            return DeliveryErrors.OrderNotReady;
        }

        if (NetworkDispatchMap.IsGlpOrder(order))
        {
            return DeliveryErrors.GlpOwnCourierOnly;
        }

        var existingDelivery = await deliveryStore.ForOrderOfAnyAsync(order.OrderId, cancellationToken);
        if (existingDelivery is not null)
        {
            return DeliveryErrors.DispatchAlreadyActive;
        }

        var existingJob = await dispatchStore.GetJobByOrderAsync(order.OrderId, cancellationToken);
        if (existingJob is not null && existingJob.Status is DispatchJobStatus.Searching or DispatchJobStatus.Assigned)
        {
            return DeliveryErrors.DispatchAlreadyActive;
        }

        var seller = await sellers.FindVisibleAsync(sellerId, cancellationToken);
        var cityState = seller is not null ? (seller.City, seller.State) : await sellers.GetCityAsync(sellerId, cancellationToken);
        var city = cityState?.City ?? "Cidade Exemplo";
        var state = cityState?.State ?? "SP";
        var storeName = seller?.TradeName ?? "Loja MAWI";
        var storeAddress = seller?.AddressLine ?? $"{city} - {state}";

        var origin = await geo.GetSellerOriginAsync(sellerId, cancellationToken);
        var pickupLat = origin?.Latitude ?? order.Latitude;
        var pickupLng = origin?.Longitude ?? order.Longitude;
        var distanceKm = Math.Max(0.5, DispatchScorer.HaversineKm(pickupLat, pickupLng, order.Latitude, order.Longitude));

        var tariff = await dispatchStore.GetTariffAsync(city, state, cancellationToken);
        var (totalFee, courierPayout, platformMargin) = tariff is not null
            ? tariff.Calculate(distanceKm, request.RequiresLargeVehicle, order.DeliveryFeeCents)
            : CityNetworkTariff.CalculateDefault(distanceKm, request.RequiresLargeVehicle, order.DeliveryFeeCents);

        var now = clock.UtcNow;
        var district = DispatchScorer.ExtractDistrict(order.AddressText);
        var job = DispatchJob.Create(
            sellerId,
            order.OrderId,
            order.Number,
            city,
            state,
            storeName,
            storeAddress,
            pickupLat,
            pickupLng,
            district,
            order.Latitude,
            order.Longitude,
            distanceKm,
            totalFee,
            courierPayout,
            platformMargin,
            request.RequiresLargeVehicle,
            options.NoCourierTimeoutMinutes,
            now);

        dispatchStore.AddJob(job);
        await engine.TryOfferNextAsync(job, now, cancellationToken);
        await dispatchStore.SaveChangesAsync(cancellationToken);

        return NetworkDispatchMap.Job(job);
    }
}

public sealed record GetOrderDispatchStatusQuery(Guid OrderId) : IQuery<DispatchJobDto>;

internal sealed class GetOrderDispatchStatusHandler(INetworkDispatchStore dispatchStore, ISellerContext sellerContext)
    : IQueryHandler<GetOrderDispatchStatusQuery, DispatchJobDto>
{
    public async Task<Result<DispatchJobDto>> Handle(GetOrderDispatchStatusQuery request, CancellationToken cancellationToken)
    {
        var job = await dispatchStore.GetJobByOrderAsync(request.OrderId, cancellationToken);
        if (job is null || job.SellerId != sellerContext.SellerId)
        {
            return DeliveryErrors.DispatchNotFound;
        }

        return NetworkDispatchMap.Job(job);
    }
}

public sealed record FallbackToOwnCourierCommand(Guid OrderId) : ICommand<DispatchJobDto>;

internal sealed class FallbackToOwnCourierHandler(
    INetworkDispatchStore dispatchStore,
    ISellerDirectory sellers,
    ISellerContext sellerContext,
    ICurrentUser user,
    IClock clock) : ICommandHandler<FallbackToOwnCourierCommand, DispatchJobDto>
{
    public async Task<Result<DispatchJobDto>> Handle(FallbackToOwnCourierCommand request, CancellationToken cancellationToken)
    {
        var sellerId = sellerContext.RequireSellerId();
        if (await sellers.GetRoleAsync(sellerId, user.UserId!.Value, cancellationToken) is not (SellerRoleNames.Owner or SellerRoleNames.Manager or SellerRoleNames.Attendant))
        {
            return Error.Forbidden("delivery.role_forbidden", "Seu papel na loja não permite alterar o modo de entrega.");
        }

        var job = await dispatchStore.GetJobByOrderAsync(request.OrderId, cancellationToken);
        if (job is null || job.SellerId != sellerId)
        {
            return DeliveryErrors.DispatchNotFound;
        }

        var result = job.MarkFallbackOwnStore(clock.UtcNow);
        if (result.IsFailure)
        {
            return result.Error;
        }

        await dispatchStore.SaveChangesAsync(cancellationToken);
        return NetworkDispatchMap.Job(job);
    }
}

public sealed record CancelOrderNoCourierCommand(Guid OrderId, string? Reason) : ICommand<DispatchJobDto>;

internal sealed class CancelOrderNoCourierHandler(
    INetworkDispatchStore dispatchStore,
    IOrderDeliveries orders,
    ISellerDirectory sellers,
    ISellerContext sellerContext,
    ICurrentUser user,
    IClock clock) : ICommandHandler<CancelOrderNoCourierCommand, DispatchJobDto>
{
    public async Task<Result<DispatchJobDto>> Handle(CancelOrderNoCourierCommand request, CancellationToken cancellationToken)
    {
        var sellerId = sellerContext.RequireSellerId();
        if (await sellers.GetRoleAsync(sellerId, user.UserId!.Value, cancellationToken) is not (SellerRoleNames.Owner or SellerRoleNames.Manager or SellerRoleNames.Attendant))
        {
            return Error.Forbidden("delivery.role_forbidden", "Seu papel na loja não permite cancelar o pedido.");
        }

        var job = await dispatchStore.GetJobByOrderAsync(request.OrderId, cancellationToken);
        if (job is null || job.SellerId != sellerId)
        {
            return DeliveryErrors.DispatchNotFound;
        }

        var marked = job.MarkCancelledNoCourier(clock.UtcNow);
        if (marked.IsFailure)
        {
            return marked.Error;
        }

        var reason = string.IsNullOrWhiteSpace(request.Reason)
            ? "Sem entregador disponível na Rede MAWI (cancelamento sem penalidade para a loja)."
            : request.Reason.Trim();
        var cancelled = await orders.CancelNoCourierAsync(job.OrderId, user.UserId!.Value, reason, cancellationToken);
        if (cancelled.IsFailure)
        {
            return cancelled.Error;
        }

        await dispatchStore.SaveChangesAsync(cancellationToken);
        return NetworkDispatchMap.Job(job);
    }
}

// ---------- Fluxos do entregador da Rede MAWI ----------

public sealed record GetCurrentNetworkOfferQuery : IQuery<NetworkOfferDto>;

internal sealed class GetCurrentNetworkOfferHandler(
    INetworkDispatchStore dispatchStore,
    DispatchEngine engine,
    ISellerContextSetter sellerScope,
    ICurrentUser user,
    IClock clock) : IQueryHandler<GetCurrentNetworkOfferQuery, NetworkOfferDto>
{
    public async Task<Result<NetworkOfferDto>> Handle(GetCurrentNetworkOfferQuery request, CancellationToken cancellationToken)
    {
        var courierId = user.UserId!.Value;
        var offer = await dispatchStore.GetCurrentPendingOfferForCourierAsync(courierId, cancellationToken);
        if (offer is null)
        {
            return DeliveryErrors.OfferNotFound;
        }

        var job = await dispatchStore.GetJobWithOffersAsync(offer.DispatchJobId, cancellationToken);
        if (job is null)
        {
            return DeliveryErrors.OfferNotFound;
        }

        var now = clock.UtcNow;
        if (now > offer.ExpiresAt)
        {
            sellerScope.SetSeller(job.SellerId);
            offer.Expire(now);
            await engine.TryOfferNextAsync(job, now, cancellationToken);
            await dispatchStore.SaveChangesAsync(cancellationToken);
            return DeliveryErrors.OfferNotFound;
        }

        return NetworkDispatchMap.Offer(offer, job);
    }
}

public sealed record AcceptNetworkOfferCommand(Guid OfferId) : ICommand<ActiveNetworkDeliveryDto>;

internal sealed class AcceptNetworkOfferHandler(
    IDeliveryStore deliveryStore,
    INetworkDispatchStore dispatchStore,
    IOrderDeliveries orders,
    ICourierDirectory couriers,
    ISellerContextSetter sellerScope,
    IEventBus bus,
    IRealtimePublisher realtime,
    ICurrentUser user,
    IClock clock) : ICommandHandler<AcceptNetworkOfferCommand, ActiveNetworkDeliveryDto>
{
    public async Task<Result<ActiveNetworkDeliveryDto>> Handle(AcceptNetworkOfferCommand request, CancellationToken cancellationToken)
    {
        var courierId = user.UserId!.Value;
        var offer = await dispatchStore.GetOfferWithJobAsync(request.OfferId, cancellationToken);
        if (offer is null || offer.CourierAccountId != courierId)
        {
            return DeliveryErrors.OfferNotFound;
        }

        if (await dispatchStore.HasActiveDeliveryAsync(courierId, cancellationToken))
        {
            return DeliveryErrors.CourierAlreadyBusy;
        }

        var job = await dispatchStore.GetJobWithOffersAsync(offer.DispatchJobId, cancellationToken);
        if (job is null)
        {
            return DeliveryErrors.OfferNotFound;
        }

        var now = clock.UtcNow;
        sellerScope.SetSeller(job.SellerId);
        var accepted = offer.Accept(now);
        if (accepted.IsFailure)
        {
            await dispatchStore.SaveChangesAsync(cancellationToken);
            return accepted.Error;
        }

        var order = await orders.GetAsync(job.OrderId, cancellationToken);
        if (order is null)
        {
            return DeliveryErrors.NotFound;
        }

        var delivery = Domain.Delivery.AssignNetwork(
            job.SellerId,
            job.OrderId,
            courierId,
            order.Lines.Any(l => !l.Removed && l.MinimumAge is > 0),
            job.DeliveryFeeCents,
            job.CourierPayoutCents,
            job.PlatformMarginCents,
            job.PickupStoreName,
            job.PickupAddress,
            job.DestinationDistrict,
            job.City,
            job.State,
            job.EstimatedDistanceKm,
            now);

        var assigned = job.MarkAssigned(courierId, delivery.Id, now);
        if (assigned.IsFailure)
        {
            return assigned.Error;
        }

        sellerScope.SetSeller(job.SellerId);
        deliveryStore.Add(delivery);
        bus.Publish(new CourierAssignedIntegrationEvent(delivery.Id, order.OrderId, job.SellerId, courierId, order.Number));
        await dispatchStore.SaveChangesAsync(cancellationToken);

        await couriers.RecordOfferOutcomeAsync(courierId, accepted: true, cancellationToken);
        await realtime.PublishAsync(RealtimeGroups.Seller(job.SellerId), RealtimeEvents.CourierAssigned, new { deliveryId = delivery.Id, orderId = order.OrderId, mode = "mawi_network" }, now, cancellationToken);
        await realtime.PublishAsync(RealtimeGroups.Order(order.OrderId), RealtimeEvents.CourierAssigned, new { deliveryId = delivery.Id, orderId = order.OrderId, mode = "mawi_network" }, now, cancellationToken);

        return NetworkDispatchMap.Active(delivery, order);
    }
}

public sealed record DeclineNetworkOfferCommand(Guid OfferId) : ICommand;

internal sealed class DeclineNetworkOfferHandler(
    INetworkDispatchStore dispatchStore,
    DispatchEngine engine,
    ICourierDirectory couriers,
    ISellerContextSetter sellerScope,
    ICurrentUser user,
    IClock clock) : ICommandHandler<DeclineNetworkOfferCommand>
{
    public async Task<Result> Handle(DeclineNetworkOfferCommand request, CancellationToken cancellationToken)
    {
        var courierId = user.UserId!.Value;
        var offer = await dispatchStore.GetOfferWithJobAsync(request.OfferId, cancellationToken);
        if (offer is null || offer.CourierAccountId != courierId)
        {
            return DeliveryErrors.OfferNotFound;
        }

        var now = clock.UtcNow;
        var declined = offer.Decline(now);
        if (declined.IsFailure)
        {
            return declined.Error;
        }

        var job = await dispatchStore.GetJobWithOffersAsync(offer.DispatchJobId, cancellationToken);
        if (job is not null)
        {
            sellerScope.SetSeller(job.SellerId);
            await engine.TryOfferNextAsync(job, now, cancellationToken);
        }

        await dispatchStore.SaveChangesAsync(cancellationToken);
        // RN-LOG-02: registra apenas estatística neutra (sem qualquer punição ou suspensão)
        await couriers.RecordOfferOutcomeAsync(courierId, accepted: false, cancellationToken);
        return Result.Success();
    }
}

public sealed record GetActiveNetworkDeliveryQuery : IQuery<ActiveNetworkDeliveryDto>;

internal sealed class GetActiveNetworkDeliveryHandler(
    INetworkDispatchStore dispatchStore,
    IOrderDeliveries orders,
    ICurrentUser user) : IQueryHandler<GetActiveNetworkDeliveryQuery, ActiveNetworkDeliveryDto>
{
    public async Task<Result<ActiveNetworkDeliveryDto>> Handle(GetActiveNetworkDeliveryQuery request, CancellationToken cancellationToken)
    {
        var delivery = await dispatchStore.GetActiveNetworkDeliveryForCourierAsync(user.UserId!.Value, cancellationToken);
        if (delivery is null)
        {
            return DeliveryErrors.NotFound;
        }

        var order = await orders.GetAsync(delivery.OrderId, cancellationToken);
        return order is null ? DeliveryErrors.NotFound : NetworkDispatchMap.Active(delivery, order);
    }
}

public sealed record PickupNetworkDeliveryCommand(Guid DeliveryId, string PickupCode) : ICommand<ActiveNetworkDeliveryDto>;

internal sealed class PickupNetworkDeliveryHandler(
    IDeliveryStore deliveryStore,
    IOrderDeliveries orders,
    ISellerContextSetter sellerScope,
    IEventBus bus,
    IRealtimePublisher realtime,
    ICurrentUser user,
    IClock clock) : ICommandHandler<PickupNetworkDeliveryCommand, ActiveNetworkDeliveryDto>
{
    public async Task<Result<ActiveNetworkDeliveryDto>> Handle(PickupNetworkDeliveryCommand request, CancellationToken cancellationToken)
    {
        var courierId = user.UserId!.Value;
        var delivery = await deliveryStore.GetOfAnyAsync(request.DeliveryId, cancellationToken);
        if (delivery is null || delivery.Mode != DeliveryMode.MawiNetwork)
        {
            return DeliveryErrors.NotFound;
        }

        if (delivery.CourierAccountId != courierId)
        {
            return Error.Forbidden("delivery.not_yours", "Essa entrega não é sua.");
        }

        var order = await orders.GetAsync(delivery.OrderId, cancellationToken);
        if (order is null)
        {
            return DeliveryErrors.NotFound;
        }

        if (!NetworkDispatchMap.MatchesPickupCode(order.Number, request.PickupCode))
        {
            return DeliveryErrors.PickupCodeInvalid;
        }

        var now = clock.UtcNow;
        var confirmed = delivery.ConfirmPickup(now);
        if (confirmed.IsFailure)
        {
            return confirmed.Error;
        }

        var moved = await orders.MarkOutForDeliveryAsync(order.OrderId, courierId, cancellationToken);
        if (moved.IsFailure)
        {
            return moved.Error;
        }

        sellerScope.SetSeller(delivery.SellerId);
        bus.Publish(new DeliveryStartedIntegrationEvent(delivery.Id, order.OrderId, delivery.SellerId, courierId));
        await deliveryStore.SaveChangesAsync(cancellationToken);

        await realtime.PublishAsync(RealtimeGroups.Order(order.OrderId), RealtimeEvents.DeliveryStatusChanged, new { deliveryId = delivery.Id, status = "on_the_way" }, now, cancellationToken);
        return NetworkDispatchMap.Active(delivery, order);
    }
}

public sealed record TrackNetworkDeliveryPositionCommand(Guid DeliveryId, double Latitude, double Longitude) : ICommand;

internal sealed class TrackNetworkDeliveryPositionHandler(
    IDeliveryStore deliveryStore,
    ICourierDirectory couriers,
    ISellerContextSetter sellerScope,
    IRealtimePublisher realtime,
    ICurrentUser user,
    IClock clock) : ICommandHandler<TrackNetworkDeliveryPositionCommand>
{
    public async Task<Result> Handle(TrackNetworkDeliveryPositionCommand request, CancellationToken cancellationToken)
    {
        var courierId = user.UserId!.Value;
        var delivery = await deliveryStore.GetOfAnyAsync(request.DeliveryId, cancellationToken);
        if (delivery is null || delivery.Mode != DeliveryMode.MawiNetwork)
        {
            return DeliveryErrors.NotFound;
        }

        if (delivery.CourierAccountId != courierId)
        {
            return Error.Forbidden("delivery.not_yours", "Essa entrega não é sua.");
        }

        var now = clock.UtcNow;
        var tracked = delivery.Track(request.Latitude, request.Longitude, now);
        if (tracked.IsFailure)
        {
            return tracked.Error;
        }

        sellerScope.SetSeller(delivery.SellerId);
        deliveryStore.Add(new CourierPosition(delivery.Id, delivery.SellerId, request.Latitude, request.Longitude, now));
        await deliveryStore.SaveChangesAsync(cancellationToken);
        await couriers.UpdateLocationAsync(courierId, request.Latitude, request.Longitude, cancellationToken);
        await realtime.PublishPositionAsync(delivery.OrderId, request.Latitude, request.Longitude, now, cancellationToken);
        return Result.Success();
    }
}

public sealed record UploadNetworkProofPhotoCommand(Guid DeliveryId, byte[] Bytes) : ICommand<ActiveNetworkDeliveryDto>;

internal sealed class UploadNetworkProofPhotoHandler(
    IDeliveryStore deliveryStore,
    IOrderDeliveries orders,
    ISellerContextSetter sellerScope,
    IImageProcessor images,
    IFileStorage storage,
    ICurrentUser user) : ICommandHandler<UploadNetworkProofPhotoCommand, ActiveNetworkDeliveryDto>
{
    public async Task<Result<ActiveNetworkDeliveryDto>> Handle(UploadNetworkProofPhotoCommand request, CancellationToken cancellationToken)
    {
        var courierId = user.UserId!.Value;
        var delivery = await deliveryStore.GetOfAnyAsync(request.DeliveryId, cancellationToken);
        if (delivery is null || delivery.Mode != DeliveryMode.MawiNetwork)
        {
            return DeliveryErrors.NotFound;
        }

        if (delivery.CourierAccountId != courierId)
        {
            return Error.Forbidden("delivery.not_yours", "Essa entrega não é sua.");
        }

        var order = await orders.GetAsync(delivery.OrderId, cancellationToken);
        if (order is null)
        {
            return DeliveryErrors.NotFound;
        }

        var image = request.Bytes.Length <= FileKinds.MaxImageBytes ? images.Process(request.Bytes, 400) : null;
        if (image is null)
        {
            return DeliveryErrors.PhotoInvalid;
        }

        var extension = image.ContentType switch { "image/png" => "png", "image/webp" => "webp", _ => "jpg" };
        var key = $"private/delivery/{delivery.SellerId:N}/{delivery.Id:N}/{Guid.CreateVersion7():N}.{extension}";
        sellerScope.SetSeller(delivery.SellerId);
        var attached = delivery.AttachProofPhoto(key);
        if (attached.IsFailure)
        {
            return attached.Error;
        }

        await storage.PutAsync(key, new MemoryStream(image.Original), image.ContentType, cancellationToken);
        await deliveryStore.SaveChangesAsync(cancellationToken);
        return NetworkDispatchMap.Active(delivery, order);
    }
}

public sealed record CompleteNetworkDeliveryCommand(Guid DeliveryId, string Code) : ICommand<ActiveNetworkDeliveryDto>;

internal sealed class CompleteNetworkDeliveryHandler(
    IDeliveryStore deliveryStore,
    IOrderDeliveries orders,
    ICourierDirectory couriers,
    ISellerContextSetter sellerScope,
    IEventBus bus,
    IRealtimePublisher realtime,
    ICurrentUser user,
    IClock clock) : ICommandHandler<CompleteNetworkDeliveryCommand, ActiveNetworkDeliveryDto>
{
    public async Task<Result<ActiveNetworkDeliveryDto>> Handle(CompleteNetworkDeliveryCommand request, CancellationToken cancellationToken)
    {
        var courierId = user.UserId!.Value;
        var delivery = await deliveryStore.GetOfAnyAsync(request.DeliveryId, cancellationToken);
        if (delivery is null || delivery.Mode != DeliveryMode.MawiNetwork)
        {
            return DeliveryErrors.NotFound;
        }

        if (delivery.CourierAccountId != courierId)
        {
            return Error.Forbidden("delivery.not_yours", "Essa entrega não é sua.");
        }

        var order = await orders.GetAsync(delivery.OrderId, cancellationToken);
        if (order is null)
        {
            return DeliveryErrors.NotFound;
        }

        var now = clock.UtcNow;
        sellerScope.SetSeller(delivery.SellerId);
        var completed = delivery.CompleteNetwork(order.DeliveryCode, request.Code, now);
        if (completed.IsFailure)
        {
            // Persiste incremento de tentativas incorretas (RN-LOG-03 / CA-LOG-03)
            if (completed.Error == DeliveryErrors.CodeWrong || completed.Error == DeliveryErrors.CodeAttemptsExceeded)
            {
                await deliveryStore.SaveChangesAsync(cancellationToken);
            }

            return completed.Error;
        }

        await FinalizeDeliveredAsync(delivery, order, courierId, withCode: true, now, orders, couriers, sellerScope, bus, realtime, deliveryStore, cancellationToken);
        return NetworkDispatchMap.Active(delivery, order);
    }

    internal static async Task FinalizeDeliveredAsync(
        Domain.Delivery delivery,
        OrderForDelivery order,
        Guid courierId,
        bool withCode,
        DateTimeOffset now,
        IOrderDeliveries orders,
        ICourierDirectory couriers,
        ISellerContextSetter sellerScope,
        IEventBus bus,
        IRealtimePublisher realtime,
        IDeliveryStore deliveryStore,
        CancellationToken cancellationToken)
    {
        await orders.MarkDeliveredAsync(order.OrderId, courierId, cancellationToken);
        realtime.ClearPositionThrottle(order.OrderId);

        var durationSeconds = delivery.PickedUpAt is { } pickedUp
            ? Math.Max(60, (int)(now - pickedUp).TotalSeconds)
            : 900;

        sellerScope.SetSeller(delivery.SellerId);
        bus.Publish(new DeliveryCompletedIntegrationEvent(delivery.Id, order.OrderId, delivery.SellerId, withCode));
        bus.Publish(new NetworkDeliveryCompletedIntegrationEvent(
            delivery.Id,
            order.OrderId,
            delivery.SellerId,
            courierId,
            delivery.DeliveryFeeCents,
            delivery.CourierPayoutCents,
            delivery.PlatformMarginCents,
            durationSeconds,
            now));

        await deliveryStore.SaveChangesAsync(cancellationToken);
        await couriers.RecordDeliveryCompletedAsync(courierId, durationSeconds, cancellationToken);
        await realtime.PublishAsync(RealtimeGroups.Order(order.OrderId), RealtimeEvents.DeliveryStatusChanged, new { deliveryId = delivery.Id, status = "delivered" }, now, cancellationToken);
    }
}

public sealed record CompleteNetworkDeliveryWithSupportCommand(Guid DeliveryId, string SupportNote) : ICommand<ActiveNetworkDeliveryDto>;

internal sealed class CompleteNetworkDeliveryWithSupportHandler(
    IDeliveryStore deliveryStore,
    IOrderDeliveries orders,
    ICourierDirectory couriers,
    ISellerContextSetter sellerScope,
    IEventBus bus,
    IRealtimePublisher realtime,
    ICurrentUser user,
    IClock clock) : ICommandHandler<CompleteNetworkDeliveryWithSupportCommand, ActiveNetworkDeliveryDto>
{
    public async Task<Result<ActiveNetworkDeliveryDto>> Handle(CompleteNetworkDeliveryWithSupportCommand request, CancellationToken cancellationToken)
    {
        var courierId = user.UserId!.Value;
        var delivery = await deliveryStore.GetOfAnyAsync(request.DeliveryId, cancellationToken);
        if (delivery is null || delivery.Mode != DeliveryMode.MawiNetwork)
        {
            return DeliveryErrors.NotFound;
        }

        if (delivery.CourierAccountId != courierId)
        {
            return Error.Forbidden("delivery.not_yours", "Essa entrega não é sua.");
        }

        var order = await orders.GetAsync(delivery.OrderId, cancellationToken);
        if (order is null)
        {
            return DeliveryErrors.NotFound;
        }

        var now = clock.UtcNow;
        var completed = delivery.CompleteNetworkWithSupport(request.SupportNote, now);
        if (completed.IsFailure)
        {
            return completed.Error;
        }

        await CompleteNetworkDeliveryHandler.FinalizeDeliveredAsync(delivery, order, courierId, withCode: false, now, orders, couriers, sellerScope, bus, realtime, deliveryStore, cancellationToken);
        return NetworkDispatchMap.Active(delivery, order);
    }
}

/// <summary>Histórico anonimizado do entregador (RN-LOG-04, CA-LOG-02): sem endereço completo nem telefone.</summary>
public sealed record ListNetworkDeliveryHistoryQuery(int Limit = 50) : IQuery<IReadOnlyList<NetworkDeliveryHistoryItemDto>>;

internal sealed class ListNetworkDeliveryHistoryHandler(
    INetworkDispatchStore dispatchStore,
    IOrderDeliveries orders,
    ICurrentUser user) : IQueryHandler<ListNetworkDeliveryHistoryQuery, IReadOnlyList<NetworkDeliveryHistoryItemDto>>
{
    public async Task<Result<IReadOnlyList<NetworkDeliveryHistoryItemDto>>> Handle(ListNetworkDeliveryHistoryQuery request, CancellationToken cancellationToken)
    {
        var items = await dispatchStore.ListCompletedNetworkDeliveriesForCourierAsync(user.UserId!.Value, Math.Clamp(request.Limit, 1, 100), cancellationToken);
        var result = new List<NetworkDeliveryHistoryItemDto>(items.Count);
        foreach (var d in items)
        {
            var order = await orders.GetAsync(d.OrderId, cancellationToken);
            result.Add(new NetworkDeliveryHistoryItemDto(
                d.Id,
                order?.Number ?? 0,
                d.DestinationDistrict ?? "Centro",
                d.DestinationCity ?? string.Empty,
                d.DestinationState ?? string.Empty,
                d.EstimatedDistanceKm ?? 0,
                d.CourierPayoutCents,
                d.ConfirmedWithCode,
                d.AssignedAt,
                d.PickedUpAt,
                d.DeliveredAt));
        }

        return result;
    }
}

// ---------- Timeouts administrativos / background ----------

public sealed record ProcessDispatchTimeoutsCommand : ICommand<ProcessDispatchTimeoutsResultDto>;

internal sealed class ProcessDispatchTimeoutsHandler(
    INetworkDispatchStore dispatchStore,
    DispatchEngine engine,
    ISellerContextSetter sellerScope,
    IRealtimePublisher realtime,
    IClock clock) : ICommandHandler<ProcessDispatchTimeoutsCommand, ProcessDispatchTimeoutsResultDto>
{
    public async Task<Result<ProcessDispatchTimeoutsResultDto>> Handle(ProcessDispatchTimeoutsCommand request, CancellationToken cancellationToken)
    {
        var now = clock.UtcNow;
        var jobs = await dispatchStore.ListSearchingJobsWithOffersAsync(cancellationToken);
        var expiredOffers = 0;
        var reoffered = 0;
        var noCourier = 0;

        foreach (var job in jobs)
        {
            var pending = job.Offers.Where(o => o.Status == DispatchOfferStatus.Pending).ToList();
            var anyExpired = false;
            var changed = false;

            foreach (var offer in pending)
            {
                if (now > offer.ExpiresAt && offer.Expire(now))
                {
                    expiredOffers++;
                    anyExpired = true;
                    changed = true;
                    await realtime.PublishAsync(
                        RealtimeGroups.Courier(offer.CourierAccountId),
                        RealtimeEvents.CourierOfferExpired,
                        new { offerId = offer.Id, dispatchJobId = job.Id },
                        now,
                        cancellationToken);
                }
            }

            var hasActivePending = job.Offers.Any(o => o.Status == DispatchOfferStatus.Pending);
            if (!hasActivePending || now >= job.TimeoutAt)
            {
                if (now >= job.TimeoutAt)
                {
                    foreach (var p in job.Offers.Where(o => o.Status == DispatchOfferStatus.Pending))
                    {
                        p.Expire(now);
                        expiredOffers++;
                        changed = true;
                    }
                }

                var next = await engine.TryOfferNextAsync(job, now, cancellationToken);
                if (next is not null)
                {
                    reoffered++;
                    changed = true;
                }
                else if (job.Status == DispatchJobStatus.NoCourierFound)
                {
                    noCourier++;
                    changed = true;
                }
            }
            else if (anyExpired)
            {
                reoffered++;
            }

            if (changed)
            {
                sellerScope.SetSeller(job.SellerId);
                await dispatchStore.SaveChangesAsync(cancellationToken);
            }
        }

        return new ProcessDispatchTimeoutsResultDto(expiredOffers, reoffered, noCourier);
    }
}
