using Mawi.Market.SharedKernel.Events;

namespace Mawi.Market.Modules.Chat.Contracts;

public static class ChatModuleInfo
{
    public const string Code = "chat";
    public const string Schema = "chat";
}

public sealed record ChatConversationOpenedIntegrationEvent(
    Guid ConversationId,
    Guid ListingId,
    Guid BuyerAccountId,
    Guid SellerAccountId) : IntegrationEvent;

public sealed record ChatMessageSentIntegrationEvent(
    Guid ConversationId,
    Guid MessageId,
    Guid ListingId,
    Guid SenderAccountId,
    Guid RecipientAccountId,
    string Kind) : IntegrationEvent;
