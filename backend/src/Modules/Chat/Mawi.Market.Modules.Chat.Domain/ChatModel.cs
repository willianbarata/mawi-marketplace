using Mawi.Market.SharedKernel.Domain;
using Mawi.Market.SharedKernel.Results;

namespace Mawi.Market.Modules.Chat.Domain;

public static class ChatErrors
{
    public static readonly Error ConversationNotFound = Error.NotFound("chat.conversation_not_found", "Conversa não encontrada.");
    public static readonly Error ListingNotAvailable = Error.NotFound("chat.listing_not_available", "Anúncio indisponível para iniciar conversa.");
    public static readonly Error CannotChatOwnListing = Error.Conflict("chat.cannot_chat_own_listing", "Você não pode iniciar conversa no próprio anúncio.");
    public static readonly Error ConversationBlocked = Error.Conflict("chat.conversation_blocked", "Esta conversa está bloqueada e não aceita novas mensagens.");
    public static readonly Error OnlyBlockerCanUnblock = Error.Forbidden("chat.only_blocker_can_unblock", "Apenas quem bloqueou pode desbloquear esta conversa.");
    public static readonly Error MessageInvalid = Error.Validation("chat.message_invalid", "Informe uma mensagem válida (até 1.500 caracteres).");
    public static readonly Error PhotoInvalid = Error.Validation("chat.photo_invalid", "Envie uma imagem JPEG, PNG ou WebP válida de até 5 MB.");
    public static readonly Error PhotoNotFound = Error.NotFound("chat.photo_not_found", "Foto não encontrada nesta conversa.");
    public static readonly Error LocationInvalid = Error.Validation("chat.location_invalid", "Informe local e coordenadas aproximadas válidas.");
    public static readonly Error OfferInvalid = Error.Validation("chat.offer_invalid", "Informe um valor positivo para a proposta.");
    public static readonly Error OnlyBuyerCanOffer = Error.Forbidden("chat.only_buyer_can_offer", "Apenas o comprador pode enviar proposta de preço.");
    public static readonly Error OnlySellerCanRespondOffer = Error.Forbidden("chat.only_seller_can_respond", "Apenas o anunciante pode aceitar ou recusar a proposta.");
    public static readonly Error OfferNotFound = Error.NotFound("chat.offer_not_found", "Proposta não encontrada nesta conversa.");
    public static readonly Error OfferAlreadyDecided = Error.Conflict("chat.offer_already_decided", "Esta proposta já foi respondida.");
    public static readonly Error OnlySellerCanMarkSold = Error.Forbidden("chat.only_seller_can_mark_sold", "Apenas o anunciante pode marcar o anúncio como vendido.");
    public static readonly Error MarkSoldFailed = Error.Conflict("chat.mark_sold_failed", "Não foi possível marcar este anúncio como vendido.");
}

public enum ChatMessageKind
{
    Text = 0,
    Photo = 1,
    Location = 2,
    Offer = 3,
    System = 4,
}

public enum OfferStatus
{
    Pending = 0,
    Accepted = 1,
    Rejected = 2,
    Withdrawn = 3,
}

/// <summary>Conversa entre comprador e anunciante sobre um anúncio (SPEC-CHT-001, RN-CLS-08).</summary>
public sealed class Conversation : AggregateRoot<Guid>
{
    private Conversation()
    {
    }

    private Conversation(Guid id) : base(id)
    {
    }

    public Guid ListingId { get; private set; }

    public string ListingTitle { get; private set; } = string.Empty;

    public string ListingSlug { get; private set; } = string.Empty;

    public Guid BuyerAccountId { get; private set; }

    public Guid SellerAccountId { get; private set; }

    public Guid? BlockedByAccountId { get; private set; }

    public DateTimeOffset? BuyerDeletedAt { get; private set; }

    public DateTimeOffset? SellerDeletedAt { get; private set; }

    public DateTimeOffset? BuyerLastReadAt { get; private set; }

    public DateTimeOffset? SellerLastReadAt { get; private set; }

    public DateTimeOffset LastMessageAt { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public bool IsBlocked => BlockedByAccountId.HasValue;

    public bool IsParticipant(Guid accountId) => accountId == BuyerAccountId || accountId == SellerAccountId;

    public Guid OtherParticipant(Guid accountId) => accountId == BuyerAccountId ? SellerAccountId : BuyerAccountId;

    public bool IsVisibleFor(Guid accountId) => accountId == BuyerAccountId
        ? BuyerDeletedAt is null
        : accountId == SellerAccountId && SellerDeletedAt is null;

    public DateTimeOffset? LastReadFor(Guid accountId) => accountId == BuyerAccountId ? BuyerLastReadAt : SellerLastReadAt;

    public static Result<Conversation> Open(
        Guid listingId,
        string listingTitle,
        string listingSlug,
        Guid buyerAccountId,
        Guid sellerAccountId,
        DateTimeOffset now)
    {
        if (buyerAccountId == sellerAccountId)
        {
            return ChatErrors.CannotChatOwnListing;
        }

        return new Conversation(Ids.New())
        {
            ListingId = listingId,
            ListingTitle = listingTitle.Length > 120 ? listingTitle[..120] : listingTitle,
            ListingSlug = listingSlug.Length > 100 ? listingSlug[..100] : listingSlug,
            BuyerAccountId = buyerAccountId,
            SellerAccountId = sellerAccountId,
            BuyerLastReadAt = now,
            LastMessageAt = now,
            CreatedAt = now,
        };
    }

    public void TouchMessage(Guid senderAccountId, DateTimeOffset now)
    {
        LastMessageAt = now;
        // Reabre a conversa na caixa de entrada do participante que recebeu nova mensagem.
        BuyerDeletedAt = null;
        SellerDeletedAt = null;
        if (senderAccountId == BuyerAccountId)
        {
            BuyerLastReadAt = now;
        }
        else if (senderAccountId == SellerAccountId)
        {
            SellerLastReadAt = now;
        }
    }

    public void MarkRead(Guid accountId, DateTimeOffset now)
    {
        if (accountId == BuyerAccountId)
        {
            BuyerLastReadAt = now;
        }
        else if (accountId == SellerAccountId)
        {
            SellerLastReadAt = now;
        }
    }

    public void Block(Guid accountId)
    {
        BlockedByAccountId ??= accountId;
    }

    public Result Unblock(Guid accountId)
    {
        if (BlockedByAccountId is null)
        {
            return Result.Success();
        }

        if (BlockedByAccountId != accountId)
        {
            return ChatErrors.OnlyBlockerCanUnblock;
        }

        BlockedByAccountId = null;
        return Result.Success();
    }

    /// <summary>RN-CLS-08: apagar conversa some apenas para quem apagou, mantendo o registro retido.</summary>
    public void DeleteFor(Guid accountId, DateTimeOffset now)
    {
        if (accountId == BuyerAccountId)
        {
            BuyerDeletedAt = now;
        }
        else if (accountId == SellerAccountId)
        {
            SellerDeletedAt = now;
        }
    }
}

public sealed class ChatMessage : Entity<Guid>
{
    public const int MaxBodyLength = 1500;

    private ChatMessage()
    {
    }

    public Guid ConversationId { get; private set; }

    public Guid SenderAccountId { get; private set; }

    public ChatMessageKind Kind { get; private set; }

    public string? Body { get; private set; }

    public string? PhotoKey { get; private set; }

    public string? PhotoContentType { get; private set; }

    public string? LocationLabel { get; private set; }

    public double? ApproxLatitude { get; private set; }

    public double? ApproxLongitude { get; private set; }

    public long? OfferPriceCents { get; private set; }

    public OfferStatus? OfferStatus { get; private set; }

    public string SafetyAlertsJson { get; private set; } = "[]";

    public DateTimeOffset CreatedAt { get; private set; }

    public static Result<ChatMessage> CreateText(Guid conversationId, Guid senderAccountId, string body, string safetyAlertsJson, DateTimeOffset now)
    {
        var trimmed = body?.Trim() ?? string.Empty;
        if (trimmed.Length is < 1 or > MaxBodyLength)
        {
            return ChatErrors.MessageInvalid;
        }

        return new ChatMessage
        {
            Id = Ids.New(),
            ConversationId = conversationId,
            SenderAccountId = senderAccountId,
            Kind = ChatMessageKind.Text,
            Body = trimmed,
            SafetyAlertsJson = string.IsNullOrWhiteSpace(safetyAlertsJson) ? "[]" : safetyAlertsJson,
            CreatedAt = now,
        };
    }

    public static ChatMessage CreatePhoto(Guid conversationId, Guid senderAccountId, string photoKey, string contentType, string? caption, DateTimeOffset now) => new()
    {
        Id = Ids.New(),
        ConversationId = conversationId,
        SenderAccountId = senderAccountId,
        Kind = ChatMessageKind.Photo,
        Body = string.IsNullOrWhiteSpace(caption) ? null : caption.Trim()[..Math.Min(caption.Trim().Length, 200)],
        PhotoKey = photoKey,
        PhotoContentType = contentType,
        SafetyAlertsJson = "[]",
        CreatedAt = now,
    };

    public static Result<ChatMessage> CreateLocation(Guid conversationId, Guid senderAccountId, string label, double latitude, double longitude, DateTimeOffset now)
    {
        var lbl = label?.Trim() ?? string.Empty;
        if (lbl.Length is < 2 or > 120 || latitude is < -90 or > 90 || longitude is < -180 or > 180)
        {
            return ChatErrors.LocationInvalid;
        }

        // Ponto aproximado para encontro (~110 m, 3 casas decimais)
        return new ChatMessage
        {
            Id = Ids.New(),
            ConversationId = conversationId,
            SenderAccountId = senderAccountId,
            Kind = ChatMessageKind.Location,
            LocationLabel = lbl,
            ApproxLatitude = Math.Round(latitude, 3, MidpointRounding.AwayFromZero),
            ApproxLongitude = Math.Round(longitude, 3, MidpointRounding.AwayFromZero),
            SafetyAlertsJson = "[]",
            CreatedAt = now,
        };
    }

    public static Result<ChatMessage> CreateOffer(Guid conversationId, Guid senderAccountId, long priceCents, string? note, DateTimeOffset now)
    {
        if (priceCents is <= 0 or > 5_000_000_000)
        {
            return ChatErrors.OfferInvalid;
        }

        return new ChatMessage
        {
            Id = Ids.New(),
            ConversationId = conversationId,
            SenderAccountId = senderAccountId,
            Kind = ChatMessageKind.Offer,
            Body = string.IsNullOrWhiteSpace(note) ? null : note.Trim()[..Math.Min(note.Trim().Length, 300)],
            OfferPriceCents = priceCents,
            OfferStatus = Domain.OfferStatus.Pending,
            SafetyAlertsJson = "[]",
            CreatedAt = now,
        };
    }

    public static ChatMessage CreateSystem(Guid conversationId, Guid actorAccountId, string text, DateTimeOffset now) => new()
    {
        Id = Ids.New(),
        ConversationId = conversationId,
        SenderAccountId = actorAccountId,
        Kind = ChatMessageKind.System,
        Body = text,
        SafetyAlertsJson = "[]",
        CreatedAt = now,
    };

    public Result RespondOffer(bool accept)
    {
        if (Kind != ChatMessageKind.Offer || OfferStatus != Domain.OfferStatus.Pending)
        {
            return ChatErrors.OfferAlreadyDecided;
        }

        OfferStatus = accept ? Domain.OfferStatus.Accepted : Domain.OfferStatus.Rejected;
        return Result.Success();
    }
}
