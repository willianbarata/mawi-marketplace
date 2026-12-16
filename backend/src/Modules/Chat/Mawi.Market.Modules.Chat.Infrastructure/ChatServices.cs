using Microsoft.EntityFrameworkCore;
using Mawi.Market.Application.Abstractions;
using Mawi.Market.Modules.Chat.Application;
using Mawi.Market.Modules.Chat.Domain;
using Mawi.Market.Modules.Chat.Infrastructure.Persistence;

namespace Mawi.Market.Modules.Chat.Infrastructure;

internal sealed class ChatStore(ChatDbContext db) : IChatStore
{
    public Task<Conversation?> GetConversationAsync(Guid id, CancellationToken cancellationToken) =>
        db.Conversations.SingleOrDefaultAsync(c => c.Id == id, cancellationToken);

    public Task<Conversation?> FindConversationAsync(Guid listingId, Guid buyerAccountId, CancellationToken cancellationToken) =>
        db.Conversations.SingleOrDefaultAsync(c => c.ListingId == listingId && c.BuyerAccountId == buyerAccountId, cancellationToken);

    public async Task<IReadOnlyList<Conversation>> ListForUserAsync(Guid accountId, CancellationToken cancellationToken) =>
        await db.Conversations.AsNoTracking()
            .Where(c => c.BuyerAccountId == accountId || c.SellerAccountId == accountId)
            .OrderByDescending(c => c.LastMessageAt)
            .Take(100)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<ChatMessage>> ListMessagesAsync(Guid conversationId, int limit, CancellationToken cancellationToken)
    {
        var latest = await db.Messages.AsNoTracking()
            .Where(m => m.ConversationId == conversationId)
            .OrderByDescending(m => m.CreatedAt)
            .Take(limit)
            .ToListAsync(cancellationToken);
        latest.Reverse();
        return latest;
    }

    public Task<ChatMessage?> GetMessageAsync(Guid conversationId, Guid messageId, CancellationToken cancellationToken) =>
        db.Messages.SingleOrDefaultAsync(m => m.ConversationId == conversationId && m.Id == messageId, cancellationToken);

    public Task<int> CountUnreadAsync(Guid conversationId, Guid accountId, DateTimeOffset? since, CancellationToken cancellationToken)
    {
        var q = db.Messages.AsNoTracking()
            .Where(m => m.ConversationId == conversationId && m.SenderAccountId != accountId);
        if (since is { } ts)
        {
            q = q.Where(m => m.CreatedAt > ts);
        }

        return q.CountAsync(cancellationToken);
    }

    public Task<ChatMessage?> GetLastMessageAsync(Guid conversationId, CancellationToken cancellationToken) =>
        db.Messages.AsNoTracking()
            .Where(m => m.ConversationId == conversationId)
            .OrderByDescending(m => m.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken);

    public void AddConversation(Conversation conversation) => db.Conversations.Add(conversation);

    public void AddMessage(ChatMessage message) => db.Messages.Add(message);

    public Task SaveChangesAsync(CancellationToken cancellationToken) => db.SaveChangesAsync(cancellationToken);
}

/// <summary>Autorização SignalR para grupos <c>chat:{id}</c>: só comprador e vendedor (RN-CHT-01).</summary>
internal sealed class ChatGroupAuthorizer(ChatDbContext db) : IChatGroupAuthorizer
{
    public Task<bool> CanJoinChatAsync(Guid accountId, Guid conversationId, CancellationToken cancellationToken) =>
        db.Conversations.AsNoTracking()
            .AnyAsync(c => c.Id == conversationId && (c.BuyerAccountId == accountId || c.SellerAccountId == accountId), cancellationToken);
}
