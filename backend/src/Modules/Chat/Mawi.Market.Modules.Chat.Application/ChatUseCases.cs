using System.Text.Json;
using Mawi.Market.Application.Abstractions;
using Mawi.Market.Application.Events;
using Mawi.Market.Application.Messaging;
using Mawi.Market.Modules.Audit.Contracts;
using Mawi.Market.Modules.Chat.Contracts;
using Mawi.Market.Modules.Chat.Domain;
using Mawi.Market.Modules.Identity.Contracts;
using Mawi.Market.Modules.Listings.Contracts;
using Mawi.Market.Modules.Trust.Contracts;
using Mawi.Market.SharedKernel.Results;
using Mawi.Market.SharedKernel.Time;

namespace Mawi.Market.Modules.Chat.Application;

public sealed class ChatOptions
{
    public const string Section = "Chat";

    public int RetentionDays { get; set; } = 180;

    public string[] QuickReplies { get; set; } =
    [
        "Ainda está disponível?",
        "Aceita troca?",
        "Qual o menor valor?",
        "Podemos combinar a retirada no bairro?",
    ];
}

public interface IChatStore
{
    Task<Conversation?> GetConversationAsync(Guid id, CancellationToken cancellationToken);

    Task<Conversation?> FindConversationAsync(Guid listingId, Guid buyerAccountId, CancellationToken cancellationToken);

    Task<IReadOnlyList<Conversation>> ListForUserAsync(Guid accountId, CancellationToken cancellationToken);

    Task<IReadOnlyList<ChatMessage>> ListMessagesAsync(Guid conversationId, int limit, CancellationToken cancellationToken);

    Task<ChatMessage?> GetMessageAsync(Guid conversationId, Guid messageId, CancellationToken cancellationToken);

    Task<int> CountUnreadAsync(Guid conversationId, Guid accountId, DateTimeOffset? since, CancellationToken cancellationToken);

    Task<ChatMessage?> GetLastMessageAsync(Guid conversationId, CancellationToken cancellationToken);

    void AddConversation(Conversation conversation);

    void AddMessage(ChatMessage message);

    Task SaveChangesAsync(CancellationToken cancellationToken);
}

// ---------- DTOs ----------

public sealed record ChatMessageDto(
    Guid Id,
    Guid ConversationId,
    Guid SenderAccountId,
    string Kind,
    string? Body,
    string? PhotoUrl,
    string? LocationLabel,
    double? ApproxLatitude,
    double? ApproxLongitude,
    long? OfferPriceCents,
    string? OfferStatus,
    IReadOnlyList<TextSafetyAlert> SafetyAlerts,
    DateTimeOffset CreatedAt);

public sealed record ConversationSummaryDto(
    Guid Id,
    Guid ListingId,
    string ListingTitle,
    string ListingSlug,
    Guid BuyerAccountId,
    Guid SellerAccountId,
    string OtherPartyName,
    bool IsBlocked,
    bool BlockedByMe,
    string? LastMessagePreview,
    DateTimeOffset LastMessageAt,
    int UnreadCount);

public sealed record ConversationDetailDto(
    Guid Id,
    Guid ListingId,
    string ListingTitle,
    string ListingSlug,
    Guid BuyerAccountId,
    Guid SellerAccountId,
    string OtherPartyName,
    bool AmSeller,
    bool IsBlocked,
    bool BlockedByMe,
    IReadOnlyList<string> QuickReplies,
    IReadOnlyList<ChatMessageDto> Messages);

public sealed record ChatPhotoDownloadDto(byte[] Bytes, string ContentType);

internal static class ChatMap
{
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);

    public static string KindName(ChatMessageKind kind) => kind switch
    {
        ChatMessageKind.Text => "text",
        ChatMessageKind.Photo => "photo",
        ChatMessageKind.Location => "location",
        ChatMessageKind.Offer => "offer",
        ChatMessageKind.System => "system",
        _ => "text",
    };

    public static string? OfferStatusName(OfferStatus? status) => status switch
    {
        OfferStatus.Pending => "pending",
        OfferStatus.Accepted => "accepted",
        OfferStatus.Rejected => "rejected",
        OfferStatus.Withdrawn => "withdrawn",
        _ => null,
    };

    public static ChatMessageDto Message(ChatMessage m)
    {
        IReadOnlyList<TextSafetyAlert> alerts;
        try
        {
            alerts = JsonSerializer.Deserialize<List<TextSafetyAlert>>(m.SafetyAlertsJson, JsonOpts) ?? [];
        }
        catch
        {
            alerts = [];
        }

        return new ChatMessageDto(
            m.Id,
            m.ConversationId,
            m.SenderAccountId,
            KindName(m.Kind),
            m.Body,
            m.PhotoKey is null ? null : $"/api/v1/me/chat/conversations/{m.ConversationId}/photos/{m.Id}",
            m.LocationLabel,
            m.ApproxLatitude,
            m.ApproxLongitude,
            m.OfferPriceCents,
            OfferStatusName(m.OfferStatus),
            alerts,
            m.CreatedAt);
    }

    public static string FirstName(string? name) =>
        string.IsNullOrWhiteSpace(name) ? "Usuário MAWI" : name.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries)[0];

    public static string SerializeAlerts(IReadOnlyList<TextSafetyAlert> alerts) =>
        JsonSerializer.Serialize(alerts, JsonOpts);
}

// ---------- Comandos e consultas ----------

public sealed record OpenConversationCommand(Guid ListingId, string? InitialMessage) : ICommand<ConversationDetailDto>;

internal sealed class OpenConversationHandler(
    IChatStore store,
    IListingModerationCallback listings,
    IAccountDirectory accounts,
    ITextSafetyAnalyzer safety,
    IRealtimePublisher realtime,
    IEventBus bus,
    ChatOptions options,
    ICurrentUser user,
    IClock clock)
    : ICommandHandler<OpenConversationCommand, ConversationDetailDto>
{
    public async Task<Result<ConversationDetailDto>> Handle(OpenConversationCommand request, CancellationToken cancellationToken)
    {
        var buyerId = user.UserId!.Value;
        var listing = await listings.GetListingAsync(request.ListingId, cancellationToken);
        if (listing is null || listing.Status != "published")
        {
            return ChatErrors.ListingNotAvailable;
        }

        if (listing.OwnerAccountId == buyerId)
        {
            return ChatErrors.CannotChatOwnListing;
        }

        var now = clock.UtcNow;
        var existing = await store.FindConversationAsync(listing.ListingId, buyerId, cancellationToken);
        var isNew = existing is null;
        var conv = existing;
        if (conv is null)
        {
            var opened = Conversation.Open(listing.ListingId, listing.Title, listing.Slug, buyerId, listing.OwnerAccountId, now);
            if (opened.IsFailure)
            {
                return opened.Error;
            }

            conv = opened.Value;
            store.AddConversation(conv);
            bus.Publish(new ChatConversationOpenedIntegrationEvent(conv.Id, conv.ListingId, conv.BuyerAccountId, conv.SellerAccountId));
        }

        ChatMessage? firstMsg = null;
        if (!string.IsNullOrWhiteSpace(request.InitialMessage))
        {
            if (conv.IsBlocked)
            {
                return ChatErrors.ConversationBlocked;
            }

            var analysis = await safety.AnalyzeAsync(buyerId, request.InitialMessage, "chat", conv.Id, cancellationToken);
            var createdMsg = ChatMessage.CreateText(conv.Id, buyerId, request.InitialMessage, ChatMap.SerializeAlerts(analysis.Alerts), now);
            if (createdMsg.IsFailure)
            {
                return createdMsg.Error;
            }

            firstMsg = createdMsg.Value;
            store.AddMessage(firstMsg);
            conv.TouchMessage(buyerId, now);
            bus.Publish(new ChatMessageSentIntegrationEvent(conv.Id, firstMsg.Id, conv.ListingId, buyerId, conv.SellerAccountId, "text"));
        }

        if (isNew || firstMsg is not null)
        {
            await store.SaveChangesAsync(cancellationToken);
        }

        if (firstMsg is not null)
        {
            await realtime.PublishAsync(RealtimeGroups.Chat(conv.Id), RealtimeEvents.ChatMessageReceived, new { conversationId = conv.Id, messageId = firstMsg.Id }, now, cancellationToken);
        }

        var messages = await store.ListMessagesAsync(conv.Id, 100, cancellationToken);
        var otherSummary = (await accounts.GetSummariesAsync([conv.SellerAccountId], cancellationToken)).FirstOrDefault();
        return new ConversationDetailDto(
            conv.Id,
            conv.ListingId,
            conv.ListingTitle,
            conv.ListingSlug,
            conv.BuyerAccountId,
            conv.SellerAccountId,
            ChatMap.FirstName(otherSummary?.Name),
            AmSeller: false,
            conv.IsBlocked,
            conv.BlockedByAccountId == buyerId,
            options.QuickReplies,
            messages.Select(ChatMap.Message).ToList());
    }
}

public sealed record ListMyConversationsQuery : IQuery<IReadOnlyList<ConversationSummaryDto>>;

internal sealed class ListMyConversationsHandler(IChatStore store, IAccountDirectory accounts, ICurrentUser user)
    : IQueryHandler<ListMyConversationsQuery, IReadOnlyList<ConversationSummaryDto>>
{
    public async Task<Result<IReadOnlyList<ConversationSummaryDto>>> Handle(ListMyConversationsQuery request, CancellationToken cancellationToken)
    {
        var me = user.UserId!.Value;
        var list = (await store.ListForUserAsync(me, cancellationToken))
            .Where(c => c.IsVisibleFor(me))
            .ToList();
        var otherIds = list.Select(c => c.OtherParticipant(me)).Distinct().ToList();
        var names = (await accounts.GetSummariesAsync(otherIds, cancellationToken))
            .ToDictionary(s => s.AccountId, s => ChatMap.FirstName(s.Name));

        var result = new List<ConversationSummaryDto>(list.Count);
        foreach (var c in list)
        {
            var last = await store.GetLastMessageAsync(c.Id, cancellationToken);
            var unread = await store.CountUnreadAsync(c.Id, me, c.LastReadFor(me), cancellationToken);
            var preview = last is null
                ? null
                : last.Kind switch
                {
                    ChatMessageKind.Photo => "[Foto]",
                    ChatMessageKind.Location => $"[Local: {last.LocationLabel}]",
                    ChatMessageKind.Offer => $"[Proposta: R$ {(last.OfferPriceCents ?? 0) / 100m:N2}]",
                    _ => last.Body,
                };
            result.Add(new ConversationSummaryDto(
                c.Id,
                c.ListingId,
                c.ListingTitle,
                c.ListingSlug,
                c.BuyerAccountId,
                c.SellerAccountId,
                names.GetValueOrDefault(c.OtherParticipant(me), "Usuário MAWI"),
                c.IsBlocked,
                c.BlockedByAccountId == me,
                preview,
                c.LastMessageAt,
                unread));
        }

        return result;
    }
}

public sealed record GetConversationDetailQuery(Guid ConversationId) : IQuery<ConversationDetailDto>;

internal sealed class GetConversationDetailHandler(IChatStore store, IAccountDirectory accounts, ChatOptions options, ICurrentUser user)
    : IQueryHandler<GetConversationDetailQuery, ConversationDetailDto>
{
    public async Task<Result<ConversationDetailDto>> Handle(GetConversationDetailQuery request, CancellationToken cancellationToken)
    {
        var me = user.UserId!.Value;
        var conv = await store.GetConversationAsync(request.ConversationId, cancellationToken);
        if (conv is null || !conv.IsParticipant(me))
        {
            return ChatErrors.ConversationNotFound;
        }

        var messages = await store.ListMessagesAsync(conv.Id, 100, cancellationToken);
        var otherId = conv.OtherParticipant(me);
        var otherSummary = (await accounts.GetSummariesAsync([otherId], cancellationToken)).FirstOrDefault();
        return new ConversationDetailDto(
            conv.Id,
            conv.ListingId,
            conv.ListingTitle,
            conv.ListingSlug,
            conv.BuyerAccountId,
            conv.SellerAccountId,
            ChatMap.FirstName(otherSummary?.Name),
            conv.SellerAccountId == me,
            conv.IsBlocked,
            conv.BlockedByAccountId == me,
            options.QuickReplies,
            messages.Select(ChatMap.Message).ToList());
    }
}

public sealed record SendChatMessageCommand(
    Guid ConversationId,
    string Kind,
    string? Body,
    string? LocationLabel,
    double? Latitude,
    double? Longitude,
    long? OfferPriceCents) : ICommand<ChatMessageDto>;

internal sealed class SendChatMessageHandler(
    IChatStore store,
    ITextSafetyAnalyzer safety,
    IRealtimePublisher realtime,
    IEventBus bus,
    ICurrentUser user,
    IClock clock)
    : ICommandHandler<SendChatMessageCommand, ChatMessageDto>
{
    public async Task<Result<ChatMessageDto>> Handle(SendChatMessageCommand request, CancellationToken cancellationToken)
    {
        var me = user.UserId!.Value;
        var conv = await store.GetConversationAsync(request.ConversationId, cancellationToken);
        if (conv is null || !conv.IsParticipant(me))
        {
            return ChatErrors.ConversationNotFound;
        }

        if (conv.IsBlocked)
        {
            return ChatErrors.ConversationBlocked;
        }

        var now = clock.UtcNow;
        var kind = (request.Kind ?? "text").Trim().ToLowerInvariant();
        Result<ChatMessage> created;
        switch (kind)
        {
            case "location":
                if (request.Latitude is null || request.Longitude is null)
                {
                    return ChatErrors.LocationInvalid;
                }

                created = ChatMessage.CreateLocation(conv.Id, me, request.LocationLabel ?? string.Empty, request.Latitude.Value, request.Longitude.Value, now);
                break;
            case "offer":
                if (me != conv.BuyerAccountId)
                {
                    return ChatErrors.OnlyBuyerCanOffer;
                }

                created = ChatMessage.CreateOffer(conv.Id, me, request.OfferPriceCents ?? 0, request.Body, now);
                break;
            default:
                var analysis = await safety.AnalyzeAsync(me, request.Body ?? string.Empty, "chat", conv.Id, cancellationToken);
                created = ChatMessage.CreateText(conv.Id, me, request.Body ?? string.Empty, ChatMap.SerializeAlerts(analysis.Alerts), now);
                break;
        }

        if (created.IsFailure)
        {
            return created.Error;
        }

        var msg = created.Value;
        store.AddMessage(msg);
        conv.TouchMessage(me, now);
        bus.Publish(new ChatMessageSentIntegrationEvent(conv.Id, msg.Id, conv.ListingId, me, conv.OtherParticipant(me), ChatMap.KindName(msg.Kind)));
        await store.SaveChangesAsync(cancellationToken);

        await realtime.PublishAsync(RealtimeGroups.Chat(conv.Id), RealtimeEvents.ChatMessageReceived, new { conversationId = conv.Id, messageId = msg.Id }, now, cancellationToken);
        return ChatMap.Message(msg);
    }
}

public sealed record UploadChatPhotoCommand(Guid ConversationId, byte[] Bytes, string? Caption) : ICommand<ChatMessageDto>;

internal sealed class UploadChatPhotoHandler(
    IChatStore store,
    IImageProcessor images,
    IFileStorage files,
    IRealtimePublisher realtime,
    IEventBus bus,
    ICurrentUser user,
    IClock clock)
    : ICommandHandler<UploadChatPhotoCommand, ChatMessageDto>
{
    public async Task<Result<ChatMessageDto>> Handle(UploadChatPhotoCommand request, CancellationToken cancellationToken)
    {
        var me = user.UserId!.Value;
        var conv = await store.GetConversationAsync(request.ConversationId, cancellationToken);
        if (conv is null || !conv.IsParticipant(me))
        {
            return ChatErrors.ConversationNotFound;
        }

        if (conv.IsBlocked)
        {
            return ChatErrors.ConversationBlocked;
        }

        var processed = request.Bytes is not null && request.Bytes.Length > 0 && request.Bytes.Length <= FileKinds.MaxImageBytes
            ? images.Process(request.Bytes, 400)
            : null;
        if (processed is null)
        {
            return ChatErrors.PhotoInvalid;
        }

        var now = clock.UtcNow;
        var ext = processed.ContentType switch { "image/png" => "png", "image/webp" => "webp", _ => "jpg" };
        var key = $"private/chat/{conv.Id:N}/{Guid.CreateVersion7():N}.{ext}";
        await files.PutAsync(key, new MemoryStream(processed.Original), processed.ContentType, cancellationToken);

        var msg = ChatMessage.CreatePhoto(conv.Id, me, key, processed.ContentType, request.Caption, now);
        store.AddMessage(msg);
        conv.TouchMessage(me, now);
        bus.Publish(new ChatMessageSentIntegrationEvent(conv.Id, msg.Id, conv.ListingId, me, conv.OtherParticipant(me), "photo"));
        await store.SaveChangesAsync(cancellationToken);

        await realtime.PublishAsync(RealtimeGroups.Chat(conv.Id), RealtimeEvents.ChatMessageReceived, new { conversationId = conv.Id, messageId = msg.Id }, now, cancellationToken);
        return ChatMap.Message(msg);
    }
}

public sealed record DownloadChatPhotoQuery(Guid ConversationId, Guid MessageId) : IQuery<ChatPhotoDownloadDto>;

internal sealed class DownloadChatPhotoHandler(IChatStore store, IFileStorage files, ICurrentUser user)
    : IQueryHandler<DownloadChatPhotoQuery, ChatPhotoDownloadDto>
{
    public async Task<Result<ChatPhotoDownloadDto>> Handle(DownloadChatPhotoQuery request, CancellationToken cancellationToken)
    {
        var me = user.UserId!.Value;
        var conv = await store.GetConversationAsync(request.ConversationId, cancellationToken);
        if (conv is null || !conv.IsParticipant(me))
        {
            return ChatErrors.ConversationNotFound;
        }

        var msg = await store.GetMessageAsync(conv.Id, request.MessageId, cancellationToken);
        if (msg?.PhotoKey is null)
        {
            return ChatErrors.PhotoNotFound;
        }

        var stored = await files.GetAsync(msg.PhotoKey, cancellationToken);
        if (stored is null)
        {
            return ChatErrors.PhotoNotFound;
        }

        await using var stream = stored.Content;
        using var ms = new MemoryStream();
        await stream.CopyToAsync(ms, cancellationToken);
        return new ChatPhotoDownloadDto(ms.ToArray(), msg.PhotoContentType ?? stored.ContentType);
    }
}

public sealed record RespondOfferCommand(Guid ConversationId, Guid MessageId, bool Accept) : ICommand<ChatMessageDto>;

internal sealed class RespondOfferHandler(
    IChatStore store,
    IRealtimePublisher realtime,
    ICurrentUser user,
    IClock clock)
    : ICommandHandler<RespondOfferCommand, ChatMessageDto>
{
    public async Task<Result<ChatMessageDto>> Handle(RespondOfferCommand request, CancellationToken cancellationToken)
    {
        var me = user.UserId!.Value;
        var conv = await store.GetConversationAsync(request.ConversationId, cancellationToken);
        if (conv is null || !conv.IsParticipant(me))
        {
            return ChatErrors.ConversationNotFound;
        }

        if (me != conv.SellerAccountId)
        {
            return ChatErrors.OnlySellerCanRespondOffer;
        }

        var offer = await store.GetMessageAsync(conv.Id, request.MessageId, cancellationToken);
        if (offer is null || offer.Kind != ChatMessageKind.Offer)
        {
            return ChatErrors.OfferNotFound;
        }

        var res = offer.RespondOffer(request.Accept);
        if (res.IsFailure)
        {
            return res.Error;
        }

        var now = clock.UtcNow;
        var label = request.Accept ? "aceita" : "recusada";
        var sys = ChatMessage.CreateSystem(conv.Id, me, $"Proposta de R$ {(offer.OfferPriceCents ?? 0) / 100m:N2} {label} pelo anunciante.", now);
        store.AddMessage(sys);
        conv.TouchMessage(me, now);
        await store.SaveChangesAsync(cancellationToken);

        await realtime.PublishAsync(RealtimeGroups.Chat(conv.Id), RealtimeEvents.ChatOfferUpdated, new { conversationId = conv.Id, messageId = offer.Id, accepted = request.Accept }, now, cancellationToken);
        return ChatMap.Message(offer);
    }
}

public sealed record MarkConversationReadCommand(Guid ConversationId) : ICommand;

internal sealed class MarkConversationReadHandler(IChatStore store, ICurrentUser user, IClock clock)
    : ICommandHandler<MarkConversationReadCommand>
{
    public async Task<Result> Handle(MarkConversationReadCommand request, CancellationToken cancellationToken)
    {
        var me = user.UserId!.Value;
        var conv = await store.GetConversationAsync(request.ConversationId, cancellationToken);
        if (conv is null || !conv.IsParticipant(me))
        {
            return ChatErrors.ConversationNotFound;
        }

        conv.MarkRead(me, clock.UtcNow);
        await store.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

public sealed record BlockConversationCommand(Guid ConversationId, bool Block) : ICommand;

internal sealed class BlockConversationHandler(IChatStore store, ICurrentUser user, IAuditTrail audit)
    : ICommandHandler<BlockConversationCommand>
{
    public async Task<Result> Handle(BlockConversationCommand request, CancellationToken cancellationToken)
    {
        var me = user.UserId!.Value;
        var conv = await store.GetConversationAsync(request.ConversationId, cancellationToken);
        if (conv is null || !conv.IsParticipant(me))
        {
            return ChatErrors.ConversationNotFound;
        }

        if (request.Block)
        {
            conv.Block(me);
            audit.Record(new AuditChange(null, "chat_conversation", conv.Id, "chat.blocked"));
        }
        else
        {
            var res = conv.Unblock(me);
            if (res.IsFailure)
            {
                return res.Error;
            }

            audit.Record(new AuditChange(null, "chat_conversation", conv.Id, "chat.unblocked"));
        }

        await store.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

public sealed record MarkSoldInChatCommand(Guid ConversationId) : ICommand;

internal sealed class MarkSoldInChatHandler(
    IChatStore store,
    IListingModerationCallback listings,
    IRealtimePublisher realtime,
    ICurrentUser user,
    IClock clock)
    : ICommandHandler<MarkSoldInChatCommand>
{
    public async Task<Result> Handle(MarkSoldInChatCommand request, CancellationToken cancellationToken)
    {
        var me = user.UserId!.Value;
        var conv = await store.GetConversationAsync(request.ConversationId, cancellationToken);
        if (conv is null || !conv.IsParticipant(me))
        {
            return ChatErrors.ConversationNotFound;
        }

        if (me != conv.SellerAccountId)
        {
            return ChatErrors.OnlySellerCanMarkSold;
        }

        var ok = await listings.MarkSoldToBuyerAsync(conv.ListingId, conv.SellerAccountId, conv.BuyerAccountId, cancellationToken);
        if (!ok)
        {
            return ChatErrors.MarkSoldFailed;
        }

        var now = clock.UtcNow;
        var sys = ChatMessage.CreateSystem(conv.Id, me, "Anúncio marcado como vendido para este comprador.", now);
        store.AddMessage(sys);
        conv.TouchMessage(me, now);
        await store.SaveChangesAsync(cancellationToken);

        await realtime.PublishAsync(RealtimeGroups.Chat(conv.Id), RealtimeEvents.ChatMessageReceived, new { conversationId = conv.Id, messageId = sys.Id }, now, cancellationToken);
        return Result.Success();
    }
}

public sealed record DeleteConversationCommand(Guid ConversationId) : ICommand;

internal sealed class DeleteConversationHandler(IChatStore store, ICurrentUser user, IClock clock)
    : ICommandHandler<DeleteConversationCommand>
{
    public async Task<Result> Handle(DeleteConversationCommand request, CancellationToken cancellationToken)
    {
        var me = user.UserId!.Value;
        var conv = await store.GetConversationAsync(request.ConversationId, cancellationToken);
        if (conv is null || !conv.IsParticipant(me))
        {
            return ChatErrors.ConversationNotFound;
        }

        conv.DeleteFor(me, clock.UtcNow);
        await store.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}
