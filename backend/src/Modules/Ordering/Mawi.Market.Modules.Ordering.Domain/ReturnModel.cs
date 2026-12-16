using Mawi.Market.SharedKernel.Domain;
using Mawi.Market.SharedKernel.Results;

namespace Mawi.Market.Modules.Ordering.Domain;

public enum ReturnReason
{
    Regret = 0,
    Defect = 1,
    WrongItem = 2,
}

public enum ReturnStatus
{
    Requested = 0,
    Approved = 1,
    ItemReturned = 2,
    Refunded = 3,
    Rejected = 4,
}

public enum ReverseLogisticsMode
{
    DropOffStore = 0,
    StorePickup = 1,
}

public sealed record ReturnItem(Guid OrderLineId, Guid? VariantId, string Name, int Quantity, long AmountCents);

public sealed record ReturnPhoto(Guid Id, string StorageKey, string ThumbKey, string ContentType);

/// <summary>
/// Solicitação de devolução ou direito de arrependimento de pedido de Lojas (SPEC-MKT-002, RN-MKT-07, CA-MKT-03).
/// Implementa <see cref="IOwnedBySeller"/> para isolamento automático por loja no <c>OrderingDbContext</c>.
/// </summary>
public sealed class ReturnRequest : AggregateRoot<Guid>, IOwnedBySeller
{
    public const int MaxPhotos = 4;
    public const int MinDescriptionLength = 10;
    public const int MaxDescriptionLength = 1000;
    public const int MaxInstructionsLength = 500;
    public const int MaxDecisionReasonLength = 300;

    private ReturnRequest()
    {
    }

    private ReturnRequest(Guid id)
        : base(id)
    {
    }

    public Guid SellerId { get; private set; }

    public Guid OrderId { get; private set; }

    public Guid? CheckoutId { get; private set; }

    public Guid CustomerId { get; private set; }

    public int OrderNumber { get; private set; }

    public string SellerName { get; private set; } = string.Empty;

    public ReturnReason Reason { get; private set; }

    public ReturnStatus Status { get; private set; }

    public ReverseLogisticsMode LogisticsMode { get; private set; }

    public string? Description { get; private set; }

    public string? ReverseInstructions { get; private set; }

    public string? SellerDecisionReason { get; private set; }

    public List<ReturnItem> Items { get; private set; } = [];

    public List<ReturnPhoto> Photos { get; private set; } = [];

    public long RefundAmountCents { get; private set; }

    public bool Restocked { get; private set; }

    public DateTimeOffset RequestedAt { get; private set; }

    public DateTimeOffset? ApprovedAt { get; private set; }

    public DateTimeOffset? StoreReviewDeadline { get; private set; }

    public DateTimeOffset? StoreConfirmDeadline { get; private set; }

    public DateTimeOffset? ReturnedAt { get; private set; }

    public DateTimeOffset? ResolvedAt { get; private set; }

    public static Result<ReturnRequest> Create(
        Order order,
        ReturnReason reason,
        ReverseLogisticsMode logisticsMode,
        string? description,
        IReadOnlyList<ReturnItem> items,
        long refundAmountCents,
        DateTimeOffset now,
        int regretWindowDays,
        int defectWindowDays,
        int storeReviewHours,
        int storeConfirmDays)
    {
        if (!order.IsRetail)
        {
            return OrderingErrors.ReturnNotEligible;
        }

        if (order.Status != OrderStatus.Delivered || order.FinishedAt is not { } deliveredAt)
        {
            return OrderingErrors.ReturnNotEligible;
        }

        if (reason == ReturnReason.Regret)
        {
            if (now > deliveredAt.AddDays(regretWindowDays))
            {
                return OrderingErrors.RegretWindowClosed;
            }
        }
        else
        {
            if (now > deliveredAt.AddDays(defectWindowDays))
            {
                return OrderingErrors.ReturnWindowClosed;
            }
        }

        var trimmed = string.IsNullOrWhiteSpace(description) ? null : description.Trim();
        if (reason != ReturnReason.Regret && (trimmed is null || trimmed.Length < MinDescriptionLength))
        {
            return OrderingErrors.ReturnDescriptionRequired;
        }

        if (trimmed is { Length: > MaxDescriptionLength })
        {
            trimmed = trimmed[..MaxDescriptionLength];
        }

        if (items.Count == 0 || refundAmountCents <= 0)
        {
            return OrderingErrors.ReturnNotEligible;
        }

        var autoApprove = reason == ReturnReason.Regret;
        var request = new ReturnRequest(Ids.New())
        {
            SellerId = order.SellerId,
            OrderId = order.Id,
            CheckoutId = order.CheckoutId,
            CustomerId = order.CustomerId,
            OrderNumber = order.Number,
            SellerName = order.SellerName,
            Reason = reason,
            Status = autoApprove ? ReturnStatus.Approved : ReturnStatus.Requested,
            LogisticsMode = logisticsMode,
            Description = trimmed,
            Items = items.ToList(),
            RefundAmountCents = refundAmountCents,
            RequestedAt = now,
            ApprovedAt = autoApprove ? now : null,
            StoreReviewDeadline = autoApprove ? null : now.AddHours(storeReviewHours),
            StoreConfirmDeadline = autoApprove ? now.AddDays(storeConfirmDays) : null,
        };

        return request;
    }

    public Result AddPhoto(ReturnPhoto photo)
    {
        if (Status is ReturnStatus.Refunded or ReturnStatus.Rejected)
        {
            return OrderingErrors.ReturnInvalidTransition;
        }

        if (Photos.Count >= MaxPhotos)
        {
            return OrderingErrors.ReturnTooManyPhotos;
        }

        var list = Photos.ToList();
        list.Add(photo);
        Photos = list;
        return Result.Success();
    }

    public Result Approve(ReverseLogisticsMode? logisticsMode, string? instructions, DateTimeOffset now, int storeConfirmDays)
    {
        if (Status != ReturnStatus.Requested)
        {
            return OrderingErrors.ReturnInvalidTransition;
        }

        Status = ReturnStatus.Approved;
        ApprovedAt = now;
        StoreReviewDeadline = null;
        StoreConfirmDeadline = now.AddDays(storeConfirmDays);
        if (logisticsMode is { } mode)
        {
            LogisticsMode = mode;
        }

        if (!string.IsNullOrWhiteSpace(instructions))
        {
            ReverseInstructions = Trim(instructions, MaxInstructionsLength);
        }

        return Result.Success();
    }

    public Result AutoApprove(DateTimeOffset now, int storeConfirmDays)
    {
        if (Status != ReturnStatus.Requested)
        {
            return OrderingErrors.ReturnInvalidTransition;
        }

        Status = ReturnStatus.Approved;
        ApprovedAt = now;
        StoreReviewDeadline = null;
        StoreConfirmDeadline = now.AddDays(storeConfirmDays);
        return Result.Success();
    }

    public Result Reject(string reason, DateTimeOffset now)
    {
        if (Status != ReturnStatus.Requested)
        {
            return OrderingErrors.ReturnInvalidTransition;
        }

        if (string.IsNullOrWhiteSpace(reason))
        {
            return OrderingErrors.ReasonRequired;
        }

        Status = ReturnStatus.Rejected;
        SellerDecisionReason = Trim(reason, MaxDecisionReasonLength);
        StoreReviewDeadline = null;
        ResolvedAt = now;
        return Result.Success();
    }

    public Result UpdateLogistics(ReverseLogisticsMode mode, string? instructions)
    {
        if (Status is not (ReturnStatus.Approved or ReturnStatus.ItemReturned))
        {
            return OrderingErrors.ReturnInvalidTransition;
        }

        LogisticsMode = mode;
        ReverseInstructions = string.IsNullOrWhiteSpace(instructions) ? null : Trim(instructions, MaxInstructionsLength);
        return Result.Success();
    }

    public Result MarkItemReturned(DateTimeOffset now)
    {
        if (Status != ReturnStatus.Approved)
        {
            return OrderingErrors.ReturnInvalidTransition;
        }

        Status = ReturnStatus.ItemReturned;
        ReturnedAt = now;
        return Result.Success();
    }

    public Result<RefundDue> ConfirmReceiptAndRefund(bool restock, DateTimeOffset now)
    {
        if (Status is not (ReturnStatus.Approved or ReturnStatus.ItemReturned))
        {
            return OrderingErrors.ReturnInvalidTransition;
        }

        Status = ReturnStatus.Refunded;
        Restocked = restock;
        ReturnedAt ??= now;
        ResolvedAt = now;
        StoreConfirmDeadline = null;
        var label = Reason == ReturnReason.Regret ? "Direito de arrependimento (CDC art. 49)" : "Devolução confirmada pela loja";
        return new RefundDue(RefundAmountCents, label);
    }

    public Result<RefundDue> AutoRefundOnTimeout(DateTimeOffset now)
    {
        if (Status is not (ReturnStatus.Approved or ReturnStatus.ItemReturned))
        {
            return OrderingErrors.ReturnInvalidTransition;
        }

        Status = ReturnStatus.Refunded;
        ResolvedAt = now;
        StoreConfirmDeadline = null;
        return new RefundDue(RefundAmountCents, "Reembolso automático: loja sem resposta em 7 dias (CA-MKT-03)");
    }

    private static string Trim(string text, int max)
    {
        var t = text.Trim();
        return t.Length <= max ? t : t[..max];
    }
}
