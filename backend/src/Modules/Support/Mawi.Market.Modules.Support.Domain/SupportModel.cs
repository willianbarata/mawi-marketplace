using Mawi.Market.SharedKernel.Domain;
using Mawi.Market.SharedKernel.Results;

namespace Mawi.Market.Modules.Support.Domain;

public static class SupportErrors
{
    public static readonly Error NotFound = Error.NotFound("support.not_found", "Chamado não encontrado.");
    public static readonly Error NotAllowed = Error.Forbidden("support.not_allowed", "Você não pode abrir ou acessar um chamado para este pedido.");
    public static readonly Error AlreadyOpen = Error.Conflict("support.already_open", "Já existe um chamado aberto para este pedido.");
    public static readonly Error WindowClosed = Error.Conflict("support.window_closed", "O prazo para abrir chamado após a entrega deste pedido já terminou.");
    public static readonly Error InvalidReason = Error.Validation("support.invalid_reason", "Motivo do chamado inválido.");
    public static readonly Error DescriptionRequired = Error.Validation("support.description_required", "Descreva o problema com pelo menos 10 caracteres.");
    public static readonly Error DescriptionTooLong = Error.Validation("support.description_too_long", "A descrição deve ter no máximo 1000 caracteres.");
    public static readonly Error InvalidDisputedAmount = Error.Validation("support.invalid_disputed_amount", "O valor em disputa não pode ser negativo nem maior que o total do pedido.");
    public static readonly Error MessageRequired = Error.Validation("support.message_required", "Escreva uma mensagem.");
    public static readonly Error MessageTooLong = Error.Validation("support.message_too_long", "A mensagem deve ter no máximo 1000 caracteres.");
    public static readonly Error TicketClosed = Error.Conflict("support.ticket_closed", "Este chamado já foi resolvido.");
    public static readonly Error RefundReasonRequired = Error.Validation("support.refund_reason_required", "Informe um motivo com pelo menos 5 caracteres para o reembolso.");
    public static readonly Error RefundReasonTooLong = Error.Validation("support.refund_reason_too_long", "O motivo do reembolso deve ter no máximo 300 caracteres.");
    public static readonly Error InvalidRefundAmount = Error.Validation("support.invalid_refund_amount", "O valor do reembolso deve ser maior que zero e até o saldo do pedido.");
    public static readonly Error InvalidResolution = Error.Validation("support.invalid_resolution", "Resolução inválida.");
    public static readonly Error RoleForbidden = Error.Forbidden("support.role_forbidden", "Seu papel na loja não permite acessar chamados de suporte.");
}

public static class SupportReasons
{
    public const string ItemMissing = "item_missing";
    public const string WrongItem = "wrong_item";
    public const string LateDelivery = "late_delivery";
    public const string NotDelivered = "not_delivered";
    public const string QualityIssue = "quality_issue";
    public const string ChargeIssue = "charge_issue";
    public const string Other = "other";

    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.Ordinal)
    {
        ItemMissing,
        WrongItem,
        LateDelivery,
        NotDelivered,
        QualityIssue,
        ChargeIssue,
        Other,
    };
}

public enum TicketStatus
{
    Open = 0,
    WaitingSeller = 1,
    WaitingCustomer = 2,
    Resolved = 3,
    Closed = 4,
}

public enum TicketResolution
{
    None = 0,
    FavorCustomer = 1,
    FavorSeller = 2,
    PartialRefund = 3,
    SlaAutoFavorCustomer = 4,
}

public sealed record TicketMessage(
    Guid Id,
    Guid? AuthorAccountId,
    string AuthorRole,
    string AuthorLabel,
    string Body,
    bool Internal,
    DateTimeOffset SentAt);

/// <summary>Chamado de suporte vinculado a um pedido (SPEC-SUP-001, RN-SUP-01..07).</summary>
public sealed class SupportTicket : AggregateRoot<Guid>, IOwnedBySeller
{
    public const int MinDescriptionLength = 10;
    public const int MaxDescriptionLength = 1000;
    public const int MaxMessageLength = 1000;
    public const int MinRefundReasonLength = 5;
    public const int MaxRefundReasonLength = 300;

    private SupportTicket()
    {
    }

    private SupportTicket(Guid id)
        : base(id)
    {
    }

    public Guid SellerId { get; private set; }

    public Guid OrderId { get; private set; }

    public int OrderNumber { get; private set; }

    public string SellerName { get; private set; } = string.Empty;

    public Guid CustomerId { get; private set; }

    /// <summary>Apenas primeiro nome do consumidor (minimização LGPD §6.7).</summary>
    public string? CustomerFirstName { get; private set; }

    public string PaymentMethod { get; private set; } = string.Empty;

    public long OrderTotalCents { get; private set; }

    public string Reason { get; private set; } = string.Empty;

    public TicketStatus Status { get; private set; }

    public TicketResolution Resolution { get; private set; }

    public long DisputedCents { get; private set; }

    /// <summary>RN-SUP-01: disputa aberta congela o repasse do valor em disputa até a decisão.</summary>
    public bool DisputeFrozen { get; private set; }

    public long RefundedCents { get; private set; }

    public Guid? LastRefundId { get; private set; }

    public DateTimeOffset FirstResponseDueAt { get; private set; }

    public DateTimeOffset? FirstRespondedAt { get; private set; }

    /// <summary>RN-SUP-02: sem resposta da loja em 48 h, decide a favor do consumidor.</summary>
    public DateTimeOffset SellerReplyDueAt { get; private set; }

    public DateTimeOffset? SellerRepliedAt { get; private set; }

    public DateTimeOffset OpenedAt { get; private set; }

    public DateTimeOffset? ResolvedAt { get; private set; }

    public Guid? ResolvedBy { get; private set; }

    public string? ResolutionNote { get; private set; }

    public List<TicketMessage> Messages { get; private set; } = [];

    public bool IsActive => Status is TicketStatus.Open or TicketStatus.WaitingSeller or TicketStatus.WaitingCustomer;

    public bool IsOnlinePayment => PaymentMethod is "pix" or "card";

    public static Result<SupportTicket> Open(
        Guid sellerId,
        string sellerName,
        Guid orderId,
        int orderNumber,
        Guid customerId,
        string? customerFullName,
        string paymentMethod,
        long orderTotalCents,
        string? reason,
        string? description,
        long disputedCents,
        DateTimeOffset? deliveredAt,
        int openWindowDays,
        int firstResponseSlaHours,
        int sellerReplySlaHours,
        DateTimeOffset now)
    {
        if (deliveredAt is { } del && now > del.AddDays(openWindowDays))
        {
            return SupportErrors.WindowClosed;
        }

        var cleanReason = reason?.Trim().ToLowerInvariant() ?? string.Empty;
        if (!SupportReasons.All.Contains(cleanReason))
        {
            return SupportErrors.InvalidReason;
        }

        var cleanDesc = description?.Trim() ?? string.Empty;
        if (cleanDesc.Length < MinDescriptionLength)
        {
            return SupportErrors.DescriptionRequired;
        }

        if (cleanDesc.Length > MaxDescriptionLength)
        {
            return SupportErrors.DescriptionTooLong;
        }

        if (disputedCents < 0 || disputedCents > orderTotalCents)
        {
            return SupportErrors.InvalidDisputedAmount;
        }

        var firstName = ExtractFirstName(customerFullName);
        var isOnline = paymentMethod is "pix" or "card";
        var ticket = new SupportTicket(Ids.New())
        {
            SellerId = sellerId,
            SellerName = sellerName.Length > 120 ? sellerName[..120] : sellerName,
            OrderId = orderId,
            OrderNumber = orderNumber,
            CustomerId = customerId,
            CustomerFirstName = firstName,
            PaymentMethod = paymentMethod,
            OrderTotalCents = orderTotalCents,
            Reason = cleanReason,
            Status = TicketStatus.Open,
            Resolution = TicketResolution.None,
            DisputedCents = disputedCents,
            DisputeFrozen = disputedCents > 0 && isOnline,
            RefundedCents = 0,
            FirstResponseDueAt = now.AddHours(firstResponseSlaHours),
            SellerReplyDueAt = now.AddHours(sellerReplySlaHours),
            OpenedAt = now,
            Messages =
            [
                new TicketMessage(Ids.New(), customerId, "customer", firstName ?? "Consumidor", cleanDesc, Internal: false, now),
            ],
        };
        return ticket;
    }

    public Result AddMessage(Guid? authorAccountId, string authorRole, string authorLabel, string? body, bool isInternal, DateTimeOffset now)
    {
        if (!IsActive)
        {
            return SupportErrors.TicketClosed;
        }

        var clean = body?.Trim() ?? string.Empty;
        if (clean.Length == 0)
        {
            return SupportErrors.MessageRequired;
        }

        if (clean.Length > MaxMessageLength)
        {
            return SupportErrors.MessageTooLong;
        }

        var internalFlag = authorRole == "operator" && isInternal;
        Messages = [.. Messages, new TicketMessage(Ids.New(), authorAccountId, authorRole, authorLabel, clean, internalFlag, now)];

        if (authorRole == "seller" && SellerRepliedAt is null)
        {
            SellerRepliedAt = now;
        }

        if (authorRole == "operator" && !internalFlag && FirstRespondedAt is null)
        {
            FirstRespondedAt = now;
        }

        if (!internalFlag)
        {
            Status = authorRole switch
            {
                "customer" => TicketStatus.WaitingSeller,
                "seller" or "operator" => TicketStatus.WaitingCustomer,
                _ => Status,
            };
        }

        return Result.Success();
    }

    public Result ValidateRefund(long amountCents, string? reason)
    {
        if (!IsActive)
        {
            return SupportErrors.TicketClosed;
        }

        if (amountCents <= 0 || RefundedCents + amountCents > OrderTotalCents)
        {
            return SupportErrors.InvalidRefundAmount;
        }

        var clean = reason?.Trim() ?? string.Empty;
        if (clean.Length < MinRefundReasonLength)
        {
            return SupportErrors.RefundReasonRequired;
        }

        if (clean.Length > MaxRefundReasonLength)
        {
            return SupportErrors.RefundReasonTooLong;
        }

        return Result.Success();
    }

    public void RecordRefund(Guid? refundId, long amountCents, string reason, Guid? actorId, DateTimeOffset now)
    {
        RefundedCents += amountCents;
        LastRefundId = refundId ?? LastRefundId;
        if (FirstRespondedAt is null)
        {
            FirstRespondedAt = now;
        }

        var formatted = (amountCents / 100m).ToString("C2", System.Globalization.CultureInfo.GetCultureInfo("pt-BR"));
        Messages =
        [
            .. Messages,
            new TicketMessage(Ids.New(), actorId, "system", "Suporte MAWI", $"Reembolso de {formatted} aprovado. Motivo: {reason.Trim()}", Internal: false, now),
        ];
    }

    public Result Resolve(TicketResolution resolution, string? note, Guid? resolvedBy, DateTimeOffset now)
    {
        if (!IsActive)
        {
            return SupportErrors.TicketClosed;
        }

        if (resolution == TicketResolution.None)
        {
            return SupportErrors.InvalidResolution;
        }

        Status = TicketStatus.Resolved;
        Resolution = resolution;
        DisputeFrozen = false;
        ResolvedAt = now;
        ResolvedBy = resolvedBy;
        if (FirstRespondedAt is null)
        {
            FirstRespondedAt = now;
        }

        var clean = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        ResolutionNote = clean is { Length: > 500 } ? clean[..500] : clean;
        var summary = clean is not null ? $"Chamado resolvido: {clean}" : "Chamado resolvido pela equipe MAWI.";
        Messages = [.. Messages, new TicketMessage(Ids.New(), resolvedBy, "system", "Suporte MAWI", summary, Internal: false, now)];
        return Result.Success();
    }

    public bool IsSlaBreached(DateTimeOffset now) =>
        IsActive && ((FirstRespondedAt is null && now > FirstResponseDueAt) || (SellerRepliedAt is null && now > SellerReplyDueAt));

    public bool IsSellerDeadlineExpired(DateTimeOffset now) =>
        IsActive && SellerRepliedAt is null && now >= SellerReplyDueAt;

    private static string? ExtractFirstName(string? fullName)
    {
        if (string.IsNullOrWhiteSpace(fullName))
        {
            return null;
        }

        var first = fullName.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries)[0];
        return first.Length > 60 ? first[..60] : first;
    }
}
