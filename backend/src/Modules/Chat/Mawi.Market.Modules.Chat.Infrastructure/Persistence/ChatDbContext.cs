using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.Extensions.DependencyInjection;
using Mawi.Market.Infrastructure;
using Mawi.Market.Infrastructure.Persistence;
using Mawi.Market.Modules.Chat.Contracts;
using Mawi.Market.Modules.Chat.Domain;

namespace Mawi.Market.Modules.Chat.Infrastructure.Persistence;

/// <summary>Schema "chat" (SPEC-CHT-001 §6.3).</summary>
public sealed class ChatDbContext(DbContextOptions<ChatDbContext> options, IServiceProvider services)
    : ModuleDbContext(options, services)
{
    public override string Schema => ChatModuleInfo.Schema;

    public DbSet<Conversation> Conversations => Set<Conversation>();

    public DbSet<ChatMessage> Messages => Set<ChatMessage>();
}

internal sealed class ConversationConfiguration : IEntityTypeConfiguration<Conversation>
{
    public void Configure(EntityTypeBuilder<Conversation> builder)
    {
        builder.ToTable("conversations");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.ListingTitle).HasMaxLength(120);
        builder.Property(x => x.ListingSlug).HasMaxLength(100);
        builder.HasIndex(x => new { x.ListingId, x.BuyerAccountId }).IsUnique();
        builder.HasIndex(x => new { x.BuyerAccountId, x.LastMessageAt });
        builder.HasIndex(x => new { x.SellerAccountId, x.LastMessageAt });
    }
}

internal sealed class ChatMessageConfiguration : IEntityTypeConfiguration<ChatMessage>
{
    public void Configure(EntityTypeBuilder<ChatMessage> builder)
    {
        builder.ToTable("messages");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Kind).HasConversion<string>().HasMaxLength(20);
        builder.Property(x => x.Body).HasMaxLength(1500);
        builder.Property(x => x.PhotoKey).HasMaxLength(260);
        builder.Property(x => x.PhotoContentType).HasMaxLength(40);
        builder.Property(x => x.LocationLabel).HasMaxLength(120);
        builder.Property(x => x.OfferStatus).HasConversion<string>().HasMaxLength(20);
        builder.Property(x => x.SafetyAlertsJson).HasColumnType("jsonb");
        builder.HasIndex(x => new { x.ConversationId, x.CreatedAt });
    }
}

internal sealed class ChatDbContextDesignFactory : IDesignTimeDbContextFactory<ChatDbContext>
{
    public ChatDbContext CreateDbContext(string[] args)
    {
        var services = new ServiceCollection().AddMarketInfrastructure().BuildServiceProvider();
        var options = new DbContextOptionsBuilder<ChatDbContext>()
            .UseNpgsql("Host=localhost;Database=mawi_market", o => o.MigrationsHistoryTable("__ef_migrations_history", ChatModuleInfo.Schema).UseNetTopologySuite())
            .UseSnakeCaseNamingConvention()
            .Options;
        return new ChatDbContext(options, services);
    }
}
