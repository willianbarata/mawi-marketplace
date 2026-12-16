using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.Extensions.DependencyInjection;
using Mawi.Market.Infrastructure;
using Mawi.Market.Infrastructure.Persistence;
using Mawi.Market.Modules.Listings.Contracts;
using Mawi.Market.Modules.Listings.Domain;

namespace Mawi.Market.Modules.Listings.Infrastructure.Persistence;

/// <summary>Schema "listings" (SPEC-CLS-001 §6.4).</summary>
public sealed class ListingsDbContext(DbContextOptions<ListingsDbContext> options, IServiceProvider services)
    : ModuleDbContext(options, services)
{
    public override string Schema => ListingsModuleInfo.Schema;

    public DbSet<Listing> Listings => Set<Listing>();

    public DbSet<ListingFavorite> Favorites => Set<ListingFavorite>();

    public DbSet<SavedSearchAlert> SavedSearchAlerts => Set<SavedSearchAlert>();

    public DbSet<SavedSearchMatch> SavedSearchMatches => Set<SavedSearchMatch>();
}

internal static class ListingJson<T>
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    public static string Write(T value) => JsonSerializer.Serialize(value, Options);

    public static T Read(string json) => JsonSerializer.Deserialize<T>(json, Options)!;

    public static readonly ValueComparer<T> Comparer = new(
        (a, b) => Write(a!) == Write(b!),
        v => Write(v).GetHashCode(StringComparison.Ordinal),
        v => Read(Write(v)));

    public static PropertyBuilder<T> Map(PropertyBuilder<T> property) =>
        property.HasConversion(v => Write(v), s => Read(s), Comparer).HasColumnType("jsonb");
}

internal sealed class ListingConfiguration : IEntityTypeConfiguration<Listing>
{
    public void Configure(EntityTypeBuilder<Listing> builder)
    {
        builder.ToTable("listings");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Title).HasMaxLength(100);
        builder.Property(x => x.NormalizedTitle).HasMaxLength(120);
        builder.Property(x => x.Slug).HasMaxLength(80);
        builder.Property(x => x.Description).HasMaxLength(2000);
        builder.Property(x => x.City).HasMaxLength(80);
        builder.Property(x => x.State).HasMaxLength(2);
        builder.Property(x => x.District).HasMaxLength(80);
        builder.Property(x => x.Condition).HasConversion<string>().HasMaxLength(20);
        builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
        builder.Property(x => x.RejectionReason).HasMaxLength(300);
        ListingJson<Dictionary<string, string>>.Map(builder.Property(x => x.Attributes));
        ListingJson<List<ListingPhoto>>.Map(builder.Property(x => x.Photos));
        builder.HasIndex(x => x.Slug).IsUnique();
        builder.HasIndex(x => new { x.OwnerAccountId, x.Status });
        builder.HasIndex(x => new { x.Status, x.City, x.State, x.PublishedAt });
        builder.HasIndex(x => new { x.Status, x.ExpiresAt });
        builder.HasIndex(x => new { x.CategoryId, x.Status });
    }
}

internal sealed class ListingFavoriteConfiguration : IEntityTypeConfiguration<ListingFavorite>
{
    public void Configure(EntityTypeBuilder<ListingFavorite> builder)
    {
        builder.ToTable("favorites");
        builder.HasKey(x => x.Id);
        builder.HasIndex(x => new { x.AccountId, x.ListingId }).IsUnique();
        builder.HasIndex(x => x.ListingId);
    }
}

internal sealed class SavedSearchAlertConfiguration : IEntityTypeConfiguration<SavedSearchAlert>
{
    public void Configure(EntityTypeBuilder<SavedSearchAlert> builder)
    {
        builder.ToTable("saved_search_alerts");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Name).HasMaxLength(80);
        builder.Property(x => x.QueryText).HasMaxLength(120);
        builder.Property(x => x.City).HasMaxLength(80);
        builder.Property(x => x.State).HasMaxLength(2);
        builder.Property(x => x.Condition).HasMaxLength(20);
        builder.HasIndex(x => new { x.AccountId, x.Active });
    }
}

internal sealed class SavedSearchMatchConfiguration : IEntityTypeConfiguration<SavedSearchMatch>
{
    public void Configure(EntityTypeBuilder<SavedSearchMatch> builder)
    {
        builder.ToTable("saved_search_matches");
        builder.HasKey(x => x.Id);
        builder.HasIndex(x => new { x.AlertId, x.ListingId }).IsUnique();
    }
}

internal sealed class ListingsDbContextDesignFactory : IDesignTimeDbContextFactory<ListingsDbContext>
{
    public ListingsDbContext CreateDbContext(string[] args)
    {
        var services = new ServiceCollection().AddMarketInfrastructure().BuildServiceProvider();
        var options = new DbContextOptionsBuilder<ListingsDbContext>()
            .UseNpgsql("Host=localhost;Database=mawi_market", o => o.MigrationsHistoryTable("__ef_migrations_history", ListingsModuleInfo.Schema).UseNetTopologySuite())
            .UseSnakeCaseNamingConvention()
            .Options;
        return new ListingsDbContext(options, services);
    }
}
