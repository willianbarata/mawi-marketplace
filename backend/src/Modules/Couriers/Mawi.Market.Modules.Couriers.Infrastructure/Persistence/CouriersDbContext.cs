using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.Extensions.DependencyInjection;
using Mawi.Market.Infrastructure;
using Mawi.Market.Infrastructure.Persistence;
using Mawi.Market.Modules.Couriers.Contracts;
using Mawi.Market.Modules.Couriers.Domain;

namespace Mawi.Market.Modules.Couriers.Infrastructure.Persistence;

/// <summary>Schema "couriers" (SPEC-LOG-001 §5).</summary>
public sealed class CouriersDbContext(DbContextOptions<CouriersDbContext> options, IServiceProvider services)
    : ModuleDbContext(options, services)
{
    public override string Schema => CouriersModuleInfo.Schema;

    public DbSet<CourierProfile> Profiles => Set<CourierProfile>();

    public DbSet<CourierDocument> Documents => Set<CourierDocument>();

    public DbSet<CourierAvailabilitySession> Sessions => Set<CourierAvailabilitySession>();

    public DbSet<CourierLedgerEntry> LedgerEntries => Set<CourierLedgerEntry>();

    public DbSet<CourierPayout> Payouts => Set<CourierPayout>();
}

internal sealed class CourierProfileConfiguration : IEntityTypeConfiguration<CourierProfile>
{
    public void Configure(EntityTypeBuilder<CourierProfile> builder)
    {
        builder.ToTable("profiles");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever();
        builder.Property(x => x.FullName).HasMaxLength(120).IsRequired();
        builder.Property(x => x.Cpf).HasMaxLength(11).IsRequired();
        builder.Property(x => x.PixKey).HasMaxLength(11).IsRequired();
        builder.Property(x => x.City).HasMaxLength(100).IsRequired();
        builder.Property(x => x.State).HasMaxLength(2).IsRequired();
        builder.Property(x => x.VehiclePlate).HasMaxLength(16);
        builder.Property(x => x.VehicleModel).HasMaxLength(80);
        builder.Property(x => x.RejectionReason).HasMaxLength(500);
        builder.HasIndex(x => x.AccountId).IsUnique();
        builder.HasIndex(x => x.Cpf).IsUnique();
        builder.HasIndex(x => new { x.City, x.State, x.Status, x.IsOnline });
        builder.HasMany(x => x.Documents).WithOne().HasForeignKey(d => d.CourierProfileId).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(x => x.Documents).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

internal sealed class CourierDocumentConfiguration : IEntityTypeConfiguration<CourierDocument>
{
    public void Configure(EntityTypeBuilder<CourierDocument> builder)
    {
        builder.ToTable("documents");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever();
        builder.Property(x => x.FileKey).HasMaxLength(260).IsRequired();
        builder.Property(x => x.ContentType).HasMaxLength(80).IsRequired();
        builder.HasIndex(x => new { x.CourierProfileId, x.Kind });
    }
}

internal sealed class CourierAvailabilitySessionConfiguration : IEntityTypeConfiguration<CourierAvailabilitySession>
{
    public void Configure(EntityTypeBuilder<CourierAvailabilitySession> builder)
    {
        builder.ToTable("availability_sessions");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever();
        builder.HasIndex(x => new { x.CourierProfileId, x.StartedAt });
    }
}

internal sealed class CourierLedgerEntryConfiguration : IEntityTypeConfiguration<CourierLedgerEntry>
{
    public void Configure(EntityTypeBuilder<CourierLedgerEntry> builder)
    {
        builder.ToTable("ledger_entries");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever();
        builder.Property(x => x.Kind).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(x => x.ReferenceKey).HasMaxLength(160).IsRequired();
        builder.Property(x => x.Description).HasMaxLength(260).IsRequired();
        builder.HasIndex(x => x.ReferenceKey).IsUnique();
        builder.HasIndex(x => new { x.CourierProfileId, x.CreatedAt });
    }
}

internal sealed class CourierPayoutConfiguration : IEntityTypeConfiguration<CourierPayout>
{
    public void Configure(EntityTypeBuilder<CourierPayout> builder)
    {
        builder.ToTable("payouts");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever();
        builder.Property(x => x.PixKey).HasMaxLength(11).IsRequired();
        builder.Property(x => x.IdempotencyKey).HasMaxLength(120).IsRequired();
        builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(20).IsRequired();
        builder.Property(x => x.ExternalRef).HasMaxLength(120);
        builder.Property(x => x.FailureReason).HasMaxLength(300);
        builder.HasIndex(x => new { x.CourierProfileId, x.IdempotencyKey }).IsUnique();
        builder.HasIndex(x => new { x.CourierProfileId, x.CreatedAt });
    }
}

internal sealed class CouriersDbContextDesignFactory : IDesignTimeDbContextFactory<CouriersDbContext>
{
    public CouriersDbContext CreateDbContext(string[] args)
    {
        var services = new ServiceCollection().AddMarketInfrastructure().BuildServiceProvider();
        var options = new DbContextOptionsBuilder<CouriersDbContext>()
            .UseNpgsql("Host=localhost;Database=mawi_market", o => o.MigrationsHistoryTable("__ef_migrations_history", CouriersModuleInfo.Schema).UseNetTopologySuite())
            .UseSnakeCaseNamingConvention()
            .Options;
        return new CouriersDbContext(options, services);
    }
}
