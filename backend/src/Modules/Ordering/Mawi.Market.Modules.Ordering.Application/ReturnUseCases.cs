using Mawi.Market.Application.Abstractions;
using Mawi.Market.Application.Events;
using Mawi.Market.Application.Messaging;
using Mawi.Market.Modules.Catalog.Contracts;
using Mawi.Market.Modules.Ordering.Contracts;
using Mawi.Market.Modules.Ordering.Domain;
using Mawi.Market.Modules.Sellers.Contracts;
using Mawi.Market.SharedKernel.Domain;
using Mawi.Market.SharedKernel.Results;
using Mawi.Market.SharedKernel.Time;
using Microsoft.Extensions.Logging;

namespace Mawi.Market.Modules.Ordering.Application;

// ---------- Métricas da loja e retirada pickup (SPEC-MKT-002) ----------

public sealed record SellerOrderMetricsDto(
    int Days,
    int TotalOrders,
    int RejectedOrders,
    int CancelledByStoreOrders,
    int ExpiredOrders,
    double CancellationRatePercent);

public sealed record GetSellerOrderMetricsQuery(int Days = 30) : IQuery<SellerOrderMetricsDto>;

internal sealed class GetSellerOrderMetricsHandler(
    IOrderingStore store,
    ISellerContext context,
    ICurrentUser user,
    ISellerDirectory sellers,
    IClock clock)
    : IQueryHandler<GetSellerOrderMetricsQuery, SellerOrderMetricsDto>
{
    public async Task<Result<SellerOrderMetricsDto>> Handle(GetSellerOrderMetricsQuery request, CancellationToken cancellationToken)
    {
        var staff = await Staff.CheckAsync(context, user, sellers, Staff.Viewers, cancellationToken);
        if (staff.IsFailure)
        {
            return staff.Error;
        }

        var days = Math.Clamp(request.Days <= 0 ? 30 : request.Days, 1, 180);
        var since = clock.UtcNow.AddDays(-days);
        var orders = await store.ListSellerOrdersSinceAsync(since, cancellationToken);

        // Ignora pedidos nunca pagos (awaiting_payment ou cancelados por payment_failed).
        var relevant = orders
            .Where(o => o.Status != OrderStatus.AwaitingPayment && !o.History.Any(h => h.Action == "payment_failed"))
            .ToList();

        var total = relevant.Count;
        var rejected = relevant.Count(o => o.Status == OrderStatus.Rejected);
        var expired = relevant.Count(o => o.Status == OrderStatus.Expired);
        var cancelledByStore = relevant.Count(o => o.Status == OrderStatus.Cancelled && o.History.Any(h => h.Action == "cancelled_by_store"));
        var rate = total == 0 ? 0.0 : Math.Round((rejected + expired + cancelledByStore) * 100.0 / total, 1);

        return new SellerOrderMetricsDto(days, total, rejected, cancelledByStore, expired, rate);
    }
}

public sealed record ConfirmPickupCommand(Guid OrderId, string Code) : ICommand<SellerOrderDto>;

internal sealed class ConfirmPickupHandler(
    IOrderingStore store,
    ISellerContext context,
    ICurrentUser user,
    ISellerDirectory sellers,
    IEventBus bus,
    IClock clock,
    ILogger<ConfirmPickupHandler> logger)
    : ICommandHandler<ConfirmPickupCommand, SellerOrderDto>
{
    public async Task<Result<SellerOrderDto>> Handle(ConfirmPickupCommand request, CancellationToken cancellationToken)
    {
        var staff = await Staff.CheckAsync(context, user, sellers, Staff.Front, cancellationToken);
        if (staff.IsFailure)
        {
            return staff.Error;
        }

        var order = await store.GetSellerOrderAsync(request.OrderId, cancellationToken);
        if (order is null)
        {
            return OrderingErrors.OrderNotFound;
        }

        var now = clock.UtcNow;
        var confirmed = order.ConfirmPickup(request.Code, staff.Value.AccountId, now);
        if (confirmed.IsFailure)
        {
            return confirmed.Error;
        }

        bus.Publish(new OrderStatusChangedIntegrationEvent(order.Id, order.SellerId, order.CustomerId, OrderMap.Status(order.Status), order.Number));
        await store.SaveChangesAsync(cancellationToken);
        logger.LogInformation("Retirada na loja confirmada: pedido {OrderId}, loja {SellerId}", order.Id, order.SellerId);
        return OrderMap.Seller(order, now);
    }
}

// ---------- DTOs de devolução e arrependimento (SPEC-MKT-002) ----------

public sealed record ReturnItemDto(Guid OrderLineId, Guid? VariantId, string Name, int Quantity, long AmountCents);

public sealed record ReturnPhotoDto(Guid Id, string Url, string ThumbUrl);

public sealed record ReturnDto(
    Guid Id,
    Guid OrderId,
    Guid? CheckoutId,
    Guid SellerId,
    string SellerName,
    int OrderNumber,
    string Reason,
    string Status,
    string LogisticsMode,
    string? Description,
    string? ReverseInstructions,
    string? SellerDecisionReason,
    IReadOnlyList<ReturnItemDto> Items,
    IReadOnlyList<ReturnPhotoDto> Photos,
    long RefundAmountCents,
    bool Restocked,
    DateTimeOffset RequestedAt,
    DateTimeOffset? ApprovedAt,
    DateTimeOffset? StoreReviewDeadline,
    DateTimeOffset? StoreConfirmDeadline,
    DateTimeOffset? ReturnedAt,
    DateTimeOffset? ResolvedAt);

internal static class ReturnMap
{
    public static string Reason(ReturnReason reason) => OrderMap.Snake(reason.ToString());

    public static ReturnReason? ParseReason(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        "regret" => ReturnReason.Regret,
        "defect" => ReturnReason.Defect,
        "wrong_item" => ReturnReason.WrongItem,
        _ => null,
    };

    public static string Status(ReturnStatus status) => OrderMap.Snake(status.ToString());

    public static ReturnStatus? ParseStatus(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        "requested" => ReturnStatus.Requested,
        "approved" => ReturnStatus.Approved,
        "item_returned" => ReturnStatus.ItemReturned,
        "refunded" => ReturnStatus.Refunded,
        "rejected" => ReturnStatus.Rejected,
        _ => null,
    };

    public static string Logistics(ReverseLogisticsMode mode) => OrderMap.Snake(mode.ToString());

    public static ReverseLogisticsMode? ParseLogistics(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        "drop_off_store" => ReverseLogisticsMode.DropOffStore,
        "store_pickup" => ReverseLogisticsMode.StorePickup,
        _ => null,
    };

    public static ReturnDto Dto(ReturnRequest r) => new(
        r.Id,
        r.OrderId,
        r.CheckoutId,
        r.SellerId,
        r.SellerName,
        r.OrderNumber,
        Reason(r.Reason),
        Status(r.Status),
        Logistics(r.LogisticsMode),
        r.Description,
        r.ReverseInstructions,
        r.SellerDecisionReason,
        r.Items.Select(i => new ReturnItemDto(i.OrderLineId, i.VariantId, i.Name, i.Quantity, i.AmountCents)).ToList(),
        r.Photos.Select(p => new ReturnPhotoDto(p.Id, $"/api/v1/returns/{r.Id}/photos/{p.Id}", $"/api/v1/returns/{r.Id}/photos/{p.Id}?thumb=1")).ToList(),
        r.RefundAmountCents,
        r.Restocked,
        r.RequestedAt,
        r.ApprovedAt,
        r.StoreReviewDeadline,
        r.StoreConfirmDeadline,
        r.ReturnedAt,
        r.ResolvedAt);
}

// ---------- Casos de uso do consumidor ----------

public sealed record RequestReturnItemInput(Guid OrderLineId, int Quantity);

public sealed record RequestReturnCommand(
    Guid OrderId,
    string Reason,
    string? LogisticsMode,
    string? Description,
    IReadOnlyList<RequestReturnItemInput>? Items = null) : ICommand<ReturnDto>;

internal sealed class RequestReturnHandler(
    IOrderingStore store,
    ICurrentUser user,
    ISellerContextSetter scope,
    OrderingOptions options,
    IEventBus bus,
    IClock clock,
    ILogger<RequestReturnHandler> logger)
    : ICommandHandler<RequestReturnCommand, ReturnDto>
{
    public async Task<Result<ReturnDto>> Handle(RequestReturnCommand request, CancellationToken cancellationToken)
    {
        var customerId = user.UserId!.Value;
        var order = await store.GetCustomerOrderAsync(request.OrderId, customerId, cancellationToken);
        if (order is null)
        {
            return OrderingErrors.OrderNotFound;
        }

        if (await store.GetReturnByOrderAsync(order.Id, cancellationToken) is not null)
        {
            return OrderingErrors.ReturnAlreadyExists;
        }

        var reason = ReturnMap.ParseReason(request.Reason);
        if (reason is null)
        {
            return OrderingErrors.ReturnReasonInvalid;
        }

        var logistics = string.IsNullOrWhiteSpace(request.LogisticsMode)
            ? ReverseLogisticsMode.DropOffStore
            : ReturnMap.ParseLogistics(request.LogisticsMode);
        if (logistics is null)
        {
            return OrderingErrors.ReturnLogisticsInvalid;
        }

        var activeLines = order.Lines.Where(l => !l.Removed).ToList();
        if (activeLines.Count == 0)
        {
            return OrderingErrors.ReturnNotEligible;
        }

        var returnItems = new List<ReturnItem>();
        bool isFullReturn;
        if (request.Items is null || request.Items.Count == 0)
        {
            isFullReturn = true;
            foreach (var l in activeLines)
            {
                returnItems.Add(new ReturnItem(l.Id, l.VariantId, l.Name, l.Quantity, l.TotalCents));
            }
        }
        else
        {
            foreach (var item in request.Items)
            {
                var line = activeLines.FirstOrDefault(l => l.Id == item.OrderLineId);
                if (line is null || item.Quantity <= 0 || item.Quantity > line.Quantity)
                {
                    return OrderingErrors.LineNotFound;
                }

                var amount = item.Quantity == line.Quantity ? line.TotalCents : line.UnitPriceCents * item.Quantity;
                returnItems.Add(new ReturnItem(line.Id, line.VariantId, line.Name, item.Quantity, amount));
            }

            isFullReturn = activeLines.All(l => returnItems.Where(i => i.OrderLineId == l.Id).Sum(i => i.Quantity) == l.Quantity);
        }

        var refundAmount = isFullReturn ? order.TotalCents : returnItems.Sum(i => i.AmountCents);
        var now = clock.UtcNow;
        var created = ReturnRequest.Create(
            order,
            reason.Value,
            logistics.Value,
            request.Description,
            returnItems,
            refundAmount,
            now,
            options.RegretWindowDays,
            options.DefectWindowDays,
            options.ReturnStoreReviewHours,
            options.ReturnStoreConfirmDays);
        if (created.IsFailure)
        {
            return created.Error;
        }

        var entity = created.Value;
        scope.SetSeller(order.SellerId);
        store.Add(entity);
        bus.Publish(new ReturnRequestedIntegrationEvent(entity.Id, order.Id, order.SellerId, order.Number, ReturnMap.Reason(entity.Reason), entity.RefundAmountCents));
        await store.SaveChangesAsync(cancellationToken);
        scope.Clear();

        logger.LogInformation(
            "Devolução aberta: {ReturnId}, pedido {OrderId}, motivo {Reason}, autoAprovada={AutoApproved}",
            entity.Id, order.Id, ReturnMap.Reason(entity.Reason), entity.Status == ReturnStatus.Approved);

        return ReturnMap.Dto(entity);
    }
}

public sealed record UploadReturnPhotoCommand(Guid ReturnId, byte[] Bytes) : ICommand<ReturnDto>;

internal sealed class UploadReturnPhotoHandler(
    IOrderingStore store,
    ICurrentUser user,
    ISellerContextSetter scope,
    IImageProcessor images,
    IFileStorage files)
    : ICommandHandler<UploadReturnPhotoCommand, ReturnDto>
{
    public async Task<Result<ReturnDto>> Handle(UploadReturnPhotoCommand request, CancellationToken cancellationToken)
    {
        var ret = await store.GetReturnOfAnyAsync(request.ReturnId, cancellationToken);
        if (ret is null || ret.CustomerId != user.UserId)
        {
            return OrderingErrors.ReturnNotFound;
        }

        if (request.Bytes.Length == 0 || request.Bytes.Length > FileKinds.MaxImageBytes)
        {
            return Error.Validation("files.invalid_image", "Envie uma imagem JPEG, PNG ou WebP de até 5 MB.");
        }

        var processed = images.Process(request.Bytes, 400);
        if (processed is null)
        {
            return Error.Validation("files.invalid_image", "Envie uma imagem JPEG, PNG ou WebP válida.");
        }

        var ext = processed.ContentType switch { "image/png" => ".png", "image/webp" => ".webp", _ => ".jpg" };
        var photoId = Ids.New();
        var key = $"returns/{ret.OrderId:N}/{ret.Id:N}/{photoId:N}{ext}";
        var thumbKey = $"returns/{ret.OrderId:N}/{ret.Id:N}/{photoId:N}_thumb.jpg";

        var added = ret.AddPhoto(new ReturnPhoto(photoId, key, thumbKey, processed.ContentType));
        if (added.IsFailure)
        {
            return added.Error;
        }

        await files.PutAsync(key, new MemoryStream(processed.Original), processed.ContentType, cancellationToken);
        await files.PutAsync(thumbKey, new MemoryStream(processed.Thumbnail), "image/jpeg", cancellationToken);

        scope.SetSeller(ret.SellerId);
        await store.SaveChangesAsync(cancellationToken);
        scope.Clear();
        return ReturnMap.Dto(ret);
    }
}

public sealed record GetMyOrderReturnQuery(Guid OrderId) : IQuery<ReturnDto>;

internal sealed class GetMyOrderReturnHandler(IOrderingStore store, ICurrentUser user) : IQueryHandler<GetMyOrderReturnQuery, ReturnDto>
{
    public async Task<Result<ReturnDto>> Handle(GetMyOrderReturnQuery request, CancellationToken cancellationToken)
    {
        var ret = await store.GetReturnByOrderAsync(request.OrderId, cancellationToken);
        return ret is null || ret.CustomerId != user.UserId ? OrderingErrors.ReturnNotFound : ReturnMap.Dto(ret);
    }
}

public sealed record ListMyReturnsQuery : IQuery<IReadOnlyList<ReturnDto>>;

internal sealed class ListMyReturnsHandler(IOrderingStore store, ICurrentUser user) : IQueryHandler<ListMyReturnsQuery, IReadOnlyList<ReturnDto>>
{
    public async Task<Result<IReadOnlyList<ReturnDto>>> Handle(ListMyReturnsQuery request, CancellationToken cancellationToken) =>
        (await store.ListCustomerReturnsAsync(user.UserId!.Value, 30, cancellationToken)).Select(ReturnMap.Dto).ToList();
}

public sealed record MarkReturnSentCommand(Guid ReturnId) : ICommand<ReturnDto>;

internal sealed class MarkReturnSentHandler(IOrderingStore store, ICurrentUser user, ISellerContextSetter scope, IClock clock)
    : ICommandHandler<MarkReturnSentCommand, ReturnDto>
{
    public async Task<Result<ReturnDto>> Handle(MarkReturnSentCommand request, CancellationToken cancellationToken)
    {
        var ret = await store.GetReturnOfAnyAsync(request.ReturnId, cancellationToken);
        if (ret is null || ret.CustomerId != user.UserId)
        {
            return OrderingErrors.ReturnNotFound;
        }

        var marked = ret.MarkItemReturned(clock.UtcNow);
        if (marked.IsFailure)
        {
            return marked.Error;
        }

        scope.SetSeller(ret.SellerId);
        await store.SaveChangesAsync(cancellationToken);
        scope.Clear();
        return ReturnMap.Dto(ret);
    }
}

public sealed record GetReturnPhotoQuery(Guid ReturnId, Guid PhotoId, bool Thumb = false) : IQuery<string>;

internal sealed class GetReturnPhotoHandler(IOrderingStore store, ICurrentUser user) : IQueryHandler<GetReturnPhotoQuery, string>
{
    public async Task<Result<string>> Handle(GetReturnPhotoQuery request, CancellationToken cancellationToken)
    {
        var ret = await store.GetReturnOfAnyAsync(request.ReturnId, cancellationToken);
        if (ret is null)
        {
            return OrderingErrors.ReturnNotFound;
        }

        var allowed = ret.CustomerId == user.UserId
            || user.SellerIds.Contains(ret.SellerId)
            || user.HasPermission("support.read");
        if (!allowed)
        {
            return OrderingErrors.ReturnNotFound;
        }

        var photo = ret.Photos.FirstOrDefault(p => p.Id == request.PhotoId);
        return photo is null ? OrderingErrors.ReturnNotFound : (request.Thumb ? photo.ThumbKey : photo.StorageKey);
    }
}

// ---------- Casos de uso da loja ----------

public sealed record ListSellerReturnsQuery(string? Status = null) : IQuery<IReadOnlyList<ReturnDto>>;

internal sealed class ListSellerReturnsHandler(IOrderingStore store, ISellerContext context, ICurrentUser user, ISellerDirectory sellers)
    : IQueryHandler<ListSellerReturnsQuery, IReadOnlyList<ReturnDto>>
{
    public async Task<Result<IReadOnlyList<ReturnDto>>> Handle(ListSellerReturnsQuery request, CancellationToken cancellationToken)
    {
        var staff = await Staff.CheckAsync(context, user, sellers, Staff.Viewers, cancellationToken);
        if (staff.IsFailure)
        {
            return staff.Error;
        }

        var parsed = string.IsNullOrWhiteSpace(request.Status) ? null : ReturnMap.ParseStatus(request.Status);
        return (await store.ListSellerReturnsAsync(parsed, 100, cancellationToken)).Select(ReturnMap.Dto).ToList();
    }
}

public sealed record GetSellerReturnQuery(Guid ReturnId) : IQuery<ReturnDto>;

internal sealed class GetSellerReturnHandler(IOrderingStore store, ISellerContext context, ICurrentUser user, ISellerDirectory sellers)
    : IQueryHandler<GetSellerReturnQuery, ReturnDto>
{
    public async Task<Result<ReturnDto>> Handle(GetSellerReturnQuery request, CancellationToken cancellationToken)
    {
        var staff = await Staff.CheckAsync(context, user, sellers, Staff.Viewers, cancellationToken);
        if (staff.IsFailure)
        {
            return staff.Error;
        }

        var ret = await store.GetSellerReturnAsync(request.ReturnId, cancellationToken);
        return ret is null ? OrderingErrors.ReturnNotFound : ReturnMap.Dto(ret);
    }
}

public sealed record ApproveReturnCommand(Guid ReturnId, string? LogisticsMode = null, string? Instructions = null) : ICommand<ReturnDto>;

internal sealed class ApproveReturnHandler(
    IOrderingStore store,
    ISellerContext context,
    ICurrentUser user,
    ISellerDirectory sellers,
    OrderingOptions options,
    IClock clock)
    : ICommandHandler<ApproveReturnCommand, ReturnDto>
{
    public async Task<Result<ReturnDto>> Handle(ApproveReturnCommand request, CancellationToken cancellationToken)
    {
        var staff = await Staff.CheckAsync(context, user, sellers, Staff.Editors, cancellationToken);
        if (staff.IsFailure)
        {
            return staff.Error;
        }

        var ret = await store.GetSellerReturnAsync(request.ReturnId, cancellationToken);
        if (ret is null)
        {
            return OrderingErrors.ReturnNotFound;
        }

        ReverseLogisticsMode? mode = null;
        if (!string.IsNullOrWhiteSpace(request.LogisticsMode))
        {
            mode = ReturnMap.ParseLogistics(request.LogisticsMode);
            if (mode is null)
            {
                return OrderingErrors.ReturnLogisticsInvalid;
            }
        }

        var approved = ret.Approve(mode, request.Instructions, clock.UtcNow, options.ReturnStoreConfirmDays);
        if (approved.IsFailure)
        {
            return approved.Error;
        }

        await store.SaveChangesAsync(cancellationToken);
        return ReturnMap.Dto(ret);
    }
}

public sealed record RejectReturnCommand(Guid ReturnId, string Reason) : ICommand<ReturnDto>;

internal sealed class RejectReturnHandler(
    IOrderingStore store,
    ISellerContext context,
    ICurrentUser user,
    ISellerDirectory sellers,
    IClock clock)
    : ICommandHandler<RejectReturnCommand, ReturnDto>
{
    public async Task<Result<ReturnDto>> Handle(RejectReturnCommand request, CancellationToken cancellationToken)
    {
        var staff = await Staff.CheckAsync(context, user, sellers, Staff.Editors, cancellationToken);
        if (staff.IsFailure)
        {
            return staff.Error;
        }

        var ret = await store.GetSellerReturnAsync(request.ReturnId, cancellationToken);
        if (ret is null)
        {
            return OrderingErrors.ReturnNotFound;
        }

        var rejected = ret.Reject(request.Reason, clock.UtcNow);
        if (rejected.IsFailure)
        {
            return rejected.Error;
        }

        await store.SaveChangesAsync(cancellationToken);
        return ReturnMap.Dto(ret);
    }
}

public sealed record UpdateReturnLogisticsCommand(Guid ReturnId, string LogisticsMode, string? Instructions) : ICommand<ReturnDto>;

internal sealed class UpdateReturnLogisticsHandler(
    IOrderingStore store,
    ISellerContext context,
    ICurrentUser user,
    ISellerDirectory sellers)
    : ICommandHandler<UpdateReturnLogisticsCommand, ReturnDto>
{
    public async Task<Result<ReturnDto>> Handle(UpdateReturnLogisticsCommand request, CancellationToken cancellationToken)
    {
        var staff = await Staff.CheckAsync(context, user, sellers, Staff.Editors, cancellationToken);
        if (staff.IsFailure)
        {
            return staff.Error;
        }

        var mode = ReturnMap.ParseLogistics(request.LogisticsMode);
        if (mode is null)
        {
            return OrderingErrors.ReturnLogisticsInvalid;
        }

        var ret = await store.GetSellerReturnAsync(request.ReturnId, cancellationToken);
        if (ret is null)
        {
            return OrderingErrors.ReturnNotFound;
        }

        var updated = ret.UpdateLogistics(mode.Value, request.Instructions);
        if (updated.IsFailure)
        {
            return updated.Error;
        }

        await store.SaveChangesAsync(cancellationToken);
        return ReturnMap.Dto(ret);
    }
}

public sealed record ConfirmReturnReceiptCommand(Guid ReturnId, bool Restock = false) : ICommand<ReturnDto>;

internal sealed class ConfirmReturnReceiptHandler(
    IOrderingStore store,
    IInventoryService inventory,
    ISellerContext context,
    ICurrentUser user,
    ISellerDirectory sellers,
    Money money,
    IClock clock,
    ILogger<ConfirmReturnReceiptHandler> logger)
    : ICommandHandler<ConfirmReturnReceiptCommand, ReturnDto>
{
    public async Task<Result<ReturnDto>> Handle(ConfirmReturnReceiptCommand request, CancellationToken cancellationToken)
    {
        var staff = await Staff.CheckAsync(context, user, sellers, Staff.Editors, cancellationToken);
        if (staff.IsFailure)
        {
            return staff.Error;
        }

        var ret = await store.GetSellerReturnAsync(request.ReturnId, cancellationToken);
        if (ret is null)
        {
            return OrderingErrors.ReturnNotFound;
        }

        var confirmed = ret.ConfirmReceiptAndRefund(request.Restock, clock.UtcNow);
        if (confirmed.IsFailure)
        {
            return confirmed.Error;
        }

        await store.SaveChangesAsync(cancellationToken);

        if (await store.GetOrderOfAnyAsync(ret.OrderId, cancellationToken) is { } order)
        {
            await money.RefundAsync(order, confirmed.Value, cancellationToken);
        }

        if (request.Restock)
        {
            var stockLines = ret.Items
                .Where(i => i.VariantId is not null)
                .Select(i => new StockReservationLine(i.VariantId!.Value, i.Quantity))
                .ToList();
            if (stockLines.Count > 0)
            {
                await inventory.RestockAsync(ret.SellerId, stockLines, cancellationToken);
            }
        }

        logger.LogInformation(
            "Recebimento de devolução confirmado e reembolsado: {ReturnId}, pedido {OrderId}, valor {AmountCents}, restock={Restock}",
            ret.Id, ret.OrderId, confirmed.Value.AmountCents, request.Restock);

        return ReturnMap.Dto(ret);
    }
}
