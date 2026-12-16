using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.Extensions.DependencyInjection;
using Mawi.Market.Infrastructure;
using Mawi.Market.Infrastructure.Persistence;
using Mawi.Market.Modules.Ads.Contracts;
using Mawi.Market.Modules.Ads.Domain;

namespace Mawi.Market.Modules.Ads.Infrastructure.Persistence;

/// <summary>Schema "ads" (SPEC-ADS-001 §6).</summary>
public sealed class AdsDbContext(DbContextOptions<AdsDbContext> options, IServiceProvider services)
    : ModuleDbContext(options, services)
{
    public override string Schema => AdsModuleInfo.Schema;

    public DbSet<AdOrder> Orders => Set<AdOrder>();

    public DbSet<ProfessionalSubscription> Subscriptions => Set<ProfessionalSubscription>();

    public DbSet<ListingMetric> Metrics => Set<ListingMetric>();
}

internal sealed class AdOrderConfiguration : IEntityTypeConfiguration<AdOrder>
{
    public void Configure(EntityTypeBuilder<AdOrder> builder)
    {
        builder.ToTable("orders");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever();
        builder.Property(x => x.PackageCode).HasMaxLength(40).IsRequired();
        builder.Property(x => x.PaymentRef).HasMaxLength(64).IsRequired();
        builder.Property(x => x.PixCode).HasMaxLength(512).IsRequired();
        builder.Property(x => x.CancelledReason).HasMaxLength(500);
        builder.HasIndex(x => new { x.AccountId, x.CreatedAt });
        builder.HasIndex(x => new { x.ListingId, x.Status, x.EndsAt });
        builder.HasIndex(x => new { x.PackageCode, x.Status, x.EndsAt });
    }
}

internal sealed class ProfessionalSubscriptionConfiguration : IEntityTypeConfiguration<ProfessionalSubscription>
{
    public void Configure(EntityTypeBuilder<ProfessionalSubscription> builder)
    {
        builder.ToTable("professional_subscriptions");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever();
        builder.HasIndex(x => x.AccountId).IsUnique();
    }
}

internal sealed class ListingMetricConfiguration : IEntityTypeConfiguration<ListingMetric>
{
    public void Configure(EntityTypeBuilder<ListingMetric> builder)
    {
        builder.ToTable("listing_metrics");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever();
        builder.HasIndex(x => x.ListingId).IsUnique();
        builder.HasIndex(x => x.OwnerAccountId);
    }
}

internal sealed class AdsDbContextDesignFactory : IDesignTimeDbContextFactory<AdsDbContext>
{
    public AdsDbContext CreateDbContext(string[] args)
    {
        var services = new ServiceCollection().AddMarketInfrastructure().BuildServiceProvider();
        var options = new DbContextOptionsBuilder<AdsDbContext>()
            .UseNpgsql("Host=localhost;Database=mawi_market", o => o.MigrationsHistoryTable("__ef_migrations_history", AdsModuleInfo.Schema).UseNetTopologySuite())
            .UseSnakeCaseNamingConvention()
            .Options;
        return new AdsDbContext(options, services);
    }
}
