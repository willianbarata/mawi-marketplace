using Mawi.Market.Application.Abstractions;
using Mawi.Market.Application.Events;
using Mawi.Market.Application.Messaging;
using Mawi.Market.Modules.Delivery.Contracts;
using Mawi.Market.Modules.Delivery.Domain;
using Mawi.Market.Modules.Identity.Contracts;
using Mawi.Market.Modules.Ordering.Contracts;
using Mawi.Market.Modules.Sellers.Contracts;
using Mawi.Market.SharedKernel.Results;
using Mawi.Market.SharedKernel.Time;

namespace Mawi.Market.Modules.Delivery.Application;

public interface IDeliveryStore
{
    Task<Domain.Delivery?> ForOrderOfAnyAsync(Guid orderId, CancellationToken cancellationToken);

    Task<Domain.Delivery?> GetOfAnyAsync(Guid deliveryId, CancellationToken cancellationToken);

    Task<IReadOnlyList<Domain.Delivery>> ActiveForCourierAsync(Guid courierAccountId, CancellationToken cancellationToken);

    Task<int> DeletePositionsBeforeAsync(DateTimeOffset cutoff, CancellationToken cancellationToken);

    void Add(Domain.Delivery delivery);

    void Add(CourierPosition position);

    Task SaveChangesAsync(CancellationToken cancellationToken);
}

public sealed record CourierDto(Guid AccountId, string? Name, string? MaskedPhone);

public sealed record DeliveryLineDto(Guid LineId, string Name, int Quantity, bool AgeRestricted, bool CylinderExchange, bool Removed);

/// <summary>O que o entregador vê. Nunca o código: ele pede ao cliente (RN-DLV1-04).</summary>
public sealed record CourierDeliveryDto(
    Guid Id,
    Guid OrderId,
    Guid SellerId,
    int OrderNumber,
    string Status,
    string? CustomerName,
    string? CustomerPhone,
    string Address,
    string? AddressReference,
    double Latitude,
    double Longitude,
    long TotalCents,
    string PaymentMethod,
    bool RequiresCode,
    bool CodeLocked,
    int CodeAttemptsLeft,
    bool RequiresCylinder,
    string? Cylinder,
    bool RequiresAgeCheck,
    bool? DocumentOk,
    IReadOnlyList<DeliveryLineDto> Lines,
    bool HasProofPhoto = false);

public sealed record SellerDeliveryDto(Guid Id, Guid OrderId, Guid CourierAccountId, string? CourierName, string Status, DateTimeOffset AssignedAt, DateTimeOffset? StartedAt, DateTimeOffset? DeliveredAt, bool ConfirmedWithCode, string? Justification, bool HasProofPhoto = false);

/// <summary>Rastreio do consumidor: posição só com a entrega em andamento (RN-DLV1-03, CA-DLV1-06).</summary>
public sealed record TrackingDto(string Status, string? CourierName, double? Latitude, double? Longitude, DateTimeOffset? PositionAt);

internal static class DeliveryMap
{
    public static string Status(DeliveryStatus s) => s switch
    {
        DeliveryStatus.Assigned => "assigned",
        DeliveryStatus.OnTheWay => "on_the_way",
        _ => "delivered",
    };

    public static bool IsCylinder(IReadOnlyDictionary<string, string> attributes) =>
        attributes.TryGetValue("troca", out var v) && v is "true" or "sim" or "1";

    public static async Task<string?> NameAsync(IAccountDirectory accounts, Guid accountId, CancellationToken cancellationToken) =>
        (await accounts.GetSummariesAsync([accountId], cancellationToken)).FirstOrDefault()?.Name;

    public static CourierDeliveryDto Courier(Domain.Delivery d, OrderForDelivery o) => new(
        d.Id, o.OrderId, o.SellerId, o.Number, Status(d.Status), o.CustomerName, o.CustomerPhone, o.AddressText, o.AddressReference, o.Latitude, o.Longitude,
        o.TotalCents, o.PaymentMethod, o.DeliveryCode is not null, d.CodeLocked, Math.Max(0, Domain.Delivery.MaxCodeAttempts - d.CodeAttempts),
        d.RequiresCylinder, d.Cylinder?.ToString().ToLowerInvariant(), d.RequiresAgeCheck, d.DocumentOk,
        o.Lines.Select(l => new DeliveryLineDto(l.LineId, l.Name, l.Quantity, l.MinimumAge is > 0, IsCylinder(l.Attributes), l.Removed)).ToList(),
        d.ProofPhotoKey is not null);
}

/// <summary>Entregadores da loja (membros com papel courier), para a atribuição.</summary>
public sealed record ListCouriersQuery : IQuery<IReadOnlyList<CourierDto>>;

internal sealed class ListCouriersHandler(ISellerDirectory sellers, IAccountDirectory accounts, ISellerContext context) : IQueryHandler<ListCouriersQuery, IReadOnlyList<CourierDto>>
{
    public async Task<Result<IReadOnlyList<CourierDto>>> Handle(ListCouriersQuery request, CancellationToken cancellationToken)
    {
        var ids = await sellers.MembersWithRoleAsync(context.RequireSellerId(), SellerRoleNames.Courier, cancellationToken);
        var summaries = await accounts.GetSummariesAsync(ids, cancellationToken);
        return summaries.Select(s => new CourierDto(s.AccountId, s.Name, s.MaskedPhone)).ToList();
    }
}

/// <summary>Atribui (ou troca, antes da saída) o entregador do pedido pronto (RN-DLV1-02).</summary>
public sealed record AssignCourierCommand(Guid OrderId, Guid CourierAccountId) : ICommand<SellerDeliveryDto>;

internal sealed class AssignCourierHandler(IDeliveryStore store, IOrderDeliveries orders, ISellerDirectory sellers, IAccountDirectory accounts, ISellerContext context, ICurrentUser user, IEventBus bus, IClock clock)
    : ICommandHandler<AssignCourierCommand, SellerDeliveryDto>
{
    public async Task<Result<SellerDeliveryDto>> Handle(AssignCourierCommand request, CancellationToken cancellationToken)
    {
        var sellerId = context.RequireSellerId();
        if (await sellers.GetRoleAsync(sellerId, user.UserId!.Value, cancellationToken) is not (SellerRoleNames.Owner or SellerRoleNames.Manager or SellerRoleNames.Attendant))
        {
            return Error.Forbidden("delivery.role_forbidden", "Seu papel na loja não permite atribuir entregas.");
        }

        var order = await orders.GetAsync(request.OrderId, cancellationToken);
        if (order is null || order.SellerId != sellerId)
        {
            return DeliveryErrors.NotFound;
        }

        if (!(await sellers.MembersWithRoleAsync(sellerId, SellerRoleNames.Courier, cancellationToken)).Contains(request.CourierAccountId))
        {
            return DeliveryErrors.NotACourier;
        }

        var now = clock.UtcNow;
        var delivery = await store.ForOrderOfAnyAsync(order.OrderId, cancellationToken);
        if (delivery is null)
        {
            if (order.Status != OrderStatuses.Ready)
            {
                return DeliveryErrors.OrderNotReady;
            }

            delivery = Domain.Delivery.Assign(sellerId, order.OrderId, request.CourierAccountId,
                order.Lines.Any(l => !l.Removed && DeliveryMap.IsCylinder(l.Attributes)),
                order.Lines.Any(l => !l.Removed && l.MinimumAge is > 0), now);
            store.Add(delivery);
        }
        else
        {
            var reassigned = delivery.Reassign(request.CourierAccountId, now);
            if (reassigned.IsFailure)
            {
                return reassigned.Error;
            }
        }

        bus.Publish(new CourierAssignedIntegrationEvent(delivery.Id, order.OrderId, delivery.SellerId, request.CourierAccountId, order.Number));
        await store.SaveChangesAsync(cancellationToken);
        return await SellerDeliveryQuery.Dto(delivery, accounts, cancellationToken);
    }
}

public sealed record GetOrderDeliveryQuery(Guid OrderId) : IQuery<SellerDeliveryDto>;

internal sealed class SellerDeliveryQuery(IDeliveryStore store, IAccountDirectory accounts, ISellerContext context) : IQueryHandler<GetOrderDeliveryQuery, SellerDeliveryDto>
{
    public static async Task<SellerDeliveryDto> Dto(Domain.Delivery d, IAccountDirectory accounts, CancellationToken cancellationToken) =>
        new(d.Id, d.OrderId, d.CourierAccountId, await DeliveryMap.NameAsync(accounts, d.CourierAccountId, cancellationToken), DeliveryMap.Status(d.Status),
            d.AssignedAt, d.StartedAt, d.DeliveredAt, d.ConfirmedWithCode, d.Justification, d.ProofPhotoKey is not null);

    public async Task<Result<SellerDeliveryDto>> Handle(GetOrderDeliveryQuery request, CancellationToken cancellationToken) =>
        await store.ForOrderOfAnyAsync(request.OrderId, cancellationToken) is { } d && d.SellerId == context.SellerId
            ? await Dto(d, accounts, cancellationToken)
            : DeliveryErrors.NotFound;
}

/// <summary>Entregas do entregador logado na loja do contexto (atribuídas e em andamento).</summary>
public sealed record ListMyDeliveriesQuery : IQuery<IReadOnlyList<CourierDeliveryDto>>;

internal sealed class ListMyDeliveriesHandler(IDeliveryStore store, IOrderDeliveries orders, ISellerDirectory sellers, ISellerContext context, ICurrentUser user)
    : IQueryHandler<ListMyDeliveriesQuery, IReadOnlyList<CourierDeliveryDto>>
{
    public async Task<Result<IReadOnlyList<CourierDeliveryDto>>> Handle(ListMyDeliveriesQuery request, CancellationToken cancellationToken)
    {
        var sellerId = context.RequireSellerId();
        var accountId = user.UserId!.Value;
        if (await sellers.GetRoleAsync(sellerId, accountId, cancellationToken) != SellerRoleNames.Courier)
        {
            return Error.Forbidden("delivery.courier_only", "Só entregadores da loja têm lista de entregas.");
        }

        var list = new List<CourierDeliveryDto>();
        foreach (var d in (await store.ActiveForCourierAsync(accountId, cancellationToken)).Where(d => d.SellerId == sellerId))
        {
            if (await orders.GetAsync(d.OrderId, cancellationToken) is { } o)
            {
                list.Add(DeliveryMap.Courier(d, o));
            }
        }

        return list;
    }
}

public enum CourierAction
{
    Start,
    Position,
    Confirm,
    Cylinder,
    AgeCheck,
}

/// <summary>Ações do entregador atribuído (CA-DLV1-01..05). Entregador de outra loja ou não atribuído: 403.</summary>
public sealed record CourierCommand(
    Guid DeliveryId,
    CourierAction Action,
    double? Latitude = null,
    double? Longitude = null,
    string? Code = null,
    string? Justification = null,
    string? Cylinder = null,
    bool? DocumentOk = null) : ICommand<CourierDeliveryDto>;

internal sealed class CourierHandler(IDeliveryStore store, IOrderDeliveries orders, ISellerContext context, ISellerContextSetter scope, ICurrentUser user, IEventBus bus, IRealtimePublisher realtime, IClock clock)
    : ICommandHandler<CourierCommand, CourierDeliveryDto>
{
    private static readonly Error NotYours = Error.Forbidden("delivery.not_yours", "Essa entrega não é sua.");

    public async Task<Result<CourierDeliveryDto>> Handle(CourierCommand request, CancellationToken cancellationToken)
    {
        var delivery = await store.GetOfAnyAsync(request.DeliveryId, cancellationToken);
        if (delivery is null)
        {
            return DeliveryErrors.NotFound;
        }

        var courierId = user.UserId!.Value;
        if (delivery.SellerId != context.SellerId || delivery.CourierAccountId != courierId)
        {
            return NotYours;
        }

        var order = await orders.GetAsync(delivery.OrderId, cancellationToken);
        if (order is null)
        {
            return DeliveryErrors.NotFound;
        }

        var now = clock.UtcNow;
        scope.SetSeller(delivery.SellerId);
        Result done;
        switch (request.Action)
        {
            case CourierAction.Start:
                done = delivery.Start(now);
                if (done.IsSuccess)
                {
                    done = await orders.MarkOutForDeliveryAsync(order.OrderId, courierId, cancellationToken);
                    if (done.IsSuccess)
                    {
                        bus.Publish(new DeliveryStartedIntegrationEvent(delivery.Id, order.OrderId, delivery.SellerId, courierId));
                    }
                }

                break;
            case CourierAction.Position:
                done = request.Latitude is { } lat && request.Longitude is { } lng ? delivery.Track(lat, lng, now) : DeliveryErrors.PositionInvalid;
                if (done.IsSuccess)
                {
                    store.Add(new CourierPosition(delivery.Id, delivery.SellerId, request.Latitude!.Value, request.Longitude!.Value, now));
                }

                break;
            case CourierAction.Cylinder:
                done = request.Cylinder?.ToLowerInvariant() switch
                {
                    "received" => delivery.ConfirmCylinder(CylinderOutcome.Received),
                    "sold" => delivery.ConfirmCylinder(CylinderOutcome.Sold),
                    _ => Error.Validation("delivery.cylinder_invalid", "Informe received ou sold."),
                };
                break;
            case CourierAction.AgeCheck:
                if (request.DocumentOk is not { } ok)
                {
                    done = Error.Validation("delivery.document_invalid", "Informe se o documento foi conferido.");
                    break;
                }

                done = delivery.CheckDocument(ok);
                if (done.IsSuccess && !ok)
                {
                    // RN-DLV1-08: sem documento, os itens 18+ voltam e são estornados (a taxa fica).
                    var lines = order.Lines.Where(l => !l.Removed && l.MinimumAge is > 0).Select(l => l.LineId).ToList();
                    if (lines.Count > 0)
                    {
                        await store.SaveChangesAsync(cancellationToken);
                        done = await orders.RemoveLinesAsync(order.OrderId, lines, "Cliente sem documento na entrega", courierId, cancellationToken);
                        scope.SetSeller(delivery.SellerId);
                    }
                }

                break;
            default:
                var attemptsBefore = delivery.CodeAttempts;
                done = delivery.Complete(order.DeliveryCode, request.Code, request.Justification, now);
                if (done.IsFailure && delivery.CodeAttempts != attemptsBefore)
                {
                    // Tentativa errada conta mesmo com a resposta de erro (CA-DLV1-02).
                    await store.SaveChangesAsync(cancellationToken);
                }

                if (done.IsSuccess)
                {
                    await store.SaveChangesAsync(cancellationToken);
                    done = await orders.MarkDeliveredAsync(order.OrderId, courierId, cancellationToken);
                    scope.SetSeller(delivery.SellerId);
                    if (done.IsSuccess)
                    {
                        bus.Publish(new DeliveryCompletedIntegrationEvent(delivery.Id, order.OrderId, delivery.SellerId, delivery.ConfirmedWithCode));
                    }
                }

                break;
        }

        if (done.IsFailure)
        {
            return done.Error;
        }

        await store.SaveChangesAsync(cancellationToken);
        if (request.Action == CourierAction.Position && delivery.Status == DeliveryStatus.OnTheWay)
        {
            await realtime.PublishPositionAsync(order.OrderId, request.Latitude!.Value, request.Longitude!.Value, now, cancellationToken);
        }
        else if (request.Action == CourierAction.Confirm)
        {
            realtime.ClearPositionThrottle(order.OrderId);
        }

        var fresh = request.Action == CourierAction.Position ? order : await orders.GetAsync(order.OrderId, cancellationToken) ?? order;
        return DeliveryMap.Courier(delivery, fresh);
    }
}

/// <summary>Foto de prova da entrega (SPEC-DLV-001 RN-DLV1-04): só o entregador atribuído, com a entrega em andamento.</summary>
public sealed record UploadProofPhotoCommand(Guid DeliveryId, byte[] Bytes) : ICommand<CourierDeliveryDto>;

internal sealed class UploadProofPhotoHandler(IDeliveryStore store, IOrderDeliveries orders, ISellerContext context, ISellerContextSetter scope, ICurrentUser user, IFileStorage files, IImageProcessor images)
    : ICommandHandler<UploadProofPhotoCommand, CourierDeliveryDto>
{
    public async Task<Result<CourierDeliveryDto>> Handle(UploadProofPhotoCommand request, CancellationToken cancellationToken)
    {
        var delivery = await store.GetOfAnyAsync(request.DeliveryId, cancellationToken);
        if (delivery is null)
        {
            return DeliveryErrors.NotFound;
        }

        if (delivery.SellerId != context.SellerId || delivery.CourierAccountId != user.UserId)
        {
            return Error.Forbidden("delivery.not_yours", "Essa entrega não é sua.");
        }

        var order = await orders.GetAsync(delivery.OrderId, cancellationToken);
        var image = request.Bytes.Length <= FileKinds.MaxImageBytes ? images.Process(request.Bytes, 400) : null;
        if (order is null || image is null)
        {
            return order is null ? DeliveryErrors.NotFound : DeliveryErrors.PhotoInvalid;
        }

        var extension = image.ContentType switch { "image/png" => "png", "image/webp" => "webp", _ => "jpg" };
        var key = $"private/delivery/{delivery.SellerId:N}/{delivery.Id:N}/{Guid.CreateVersion7():N}.{extension}";
        scope.SetSeller(delivery.SellerId);
        var attached = delivery.AttachProofPhoto(key);
        if (attached.IsFailure)
        {
            return attached.Error;
        }

        await files.PutAsync(key, new MemoryStream(image.Original), image.ContentType, cancellationToken);
        await store.SaveChangesAsync(cancellationToken);
        return DeliveryMap.Courier(delivery, order);
    }
}

/// <summary>Chave da foto de prova para a loja (disputa).</summary>
public sealed record GetProofPhotoQuery(Guid OrderId) : IQuery<string>;

internal sealed class GetProofPhotoHandler(IDeliveryStore store, ISellerContext context) : IQueryHandler<GetProofPhotoQuery, string>
{
    public async Task<Result<string>> Handle(GetProofPhotoQuery request, CancellationToken cancellationToken) =>
        await store.ForOrderOfAnyAsync(request.OrderId, cancellationToken) is { ProofPhotoKey: { } key } d && d.SellerId == context.SellerId
            ? key
            : DeliveryErrors.NotFound;
}

public sealed record GetTrackingQuery(Guid OrderId) : IQuery<TrackingDto>;

internal sealed class GetTrackingHandler(IDeliveryStore store, IOrderDeliveries orders, IAccountDirectory accounts, ICurrentUser user) : IQueryHandler<GetTrackingQuery, TrackingDto>
{
    public async Task<Result<TrackingDto>> Handle(GetTrackingQuery request, CancellationToken cancellationToken)
    {
        var order = await orders.GetAsync(request.OrderId, cancellationToken);
        if (order is null || order.CustomerId != user.UserId)
        {
            return DeliveryErrors.NotFound;
        }

        var delivery = await store.ForOrderOfAnyAsync(order.OrderId, cancellationToken);
        if (delivery is null)
        {
            return new TrackingDto(order.Status, null, null, null, null);
        }

        var name = await DeliveryMap.NameAsync(accounts, delivery.CourierAccountId, cancellationToken);
        return delivery.Status == DeliveryStatus.OnTheWay
            ? new TrackingDto(order.Status, name, delivery.LastLatitude, delivery.LastLongitude, delivery.LastPositionAt)
            : new TrackingDto(order.Status, name, null, null, null);
    }
}

/// <summary>Apaga posições com mais de 30 dias (RN-DLV1-03).</summary>
public sealed record PurgePositionsCommand : ICommand<int>;

internal sealed class PurgePositionsHandler(IDeliveryStore store, IClock clock) : ICommandHandler<PurgePositionsCommand, int>
{
    public async Task<Result<int>> Handle(PurgePositionsCommand request, CancellationToken cancellationToken) =>
        await store.DeletePositionsBeforeAsync(clock.UtcNow.AddDays(-30), cancellationToken);
}

internal sealed class DeliveryReviews(IDeliveryStore store) : IDeliveryReviews
{
    public async Task<Guid?> GetCourierAccountIdForOrderAsync(Guid orderId, CancellationToken cancellationToken) =>
        (await store.ForOrderOfAnyAsync(orderId, cancellationToken))?.CourierAccountId;
}
