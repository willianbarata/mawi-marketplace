using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.Extensions.DependencyInjection;
using Mawi.Market.Infrastructure;
using Mawi.Market.Infrastructure.Persistence;
using Mawi.Market.Modules.Trust.Contracts;
using Mawi.Market.Modules.Trust.Domain;

namespace Mawi.Market.Modules.Trust.Infrastructure.Persistence;

/// <summary>Schema "trust" (SPEC-TNS-001 §6.3).</summary>
public sealed class TrustDbContext(DbContextOptions<TrustDbContext> options, IServiceProvider services)
    : ModuleDbContext(options, services)
{
    public override string Schema => TrustModuleInfo.Schema;

    public DbSet<ProhibitedTerm> ProhibitedTerms => Set<ProhibitedTerm>();

    public DbSet<ProhibitedTermHistory> ProhibitedTermHistory => Set<ProhibitedTermHistory>();

    public DbSet<ModerationCase> ModerationCases => Set<ModerationCase>();

    public DbSet<ModerationDecision> ModerationDecisions => Set<ModerationDecision>();

    public DbSet<TrustReport> Reports => Set<TrustReport>();

    public DbSet<ModerationAppeal> Appeals => Set<ModerationAppeal>();

    public DbSet<AccountSanction> Sanctions => Set<AccountSanction>();

    public DbSet<BanIdentifier> BanIdentifiers => Set<BanIdentifier>();

    public DbSet<RiskSignal> RiskSignals => Set<RiskSignal>();
}

internal sealed class ProhibitedTermConfiguration : IEntityTypeConfiguration<ProhibitedTerm>
{
    public void Configure(EntityTypeBuilder<ProhibitedTerm> builder)
    {
        builder.ToTable("prohibited_terms");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Term).HasMaxLength(80);
        builder.Property(x => x.NormalizedTerm).HasMaxLength(80);
        builder.Property(x => x.CategoryGroup).HasMaxLength(60);
        builder.Property(x => x.Severity).HasConversion<string>().HasMaxLength(16);
        builder.Property(x => x.ReasonMessage).HasMaxLength(300);
        builder.HasIndex(x => x.NormalizedTerm).IsUnique();
        builder.HasIndex(x => x.Active);
    }
}

internal sealed class ProhibitedTermHistoryConfiguration : IEntityTypeConfiguration<ProhibitedTermHistory>
{
    public void Configure(EntityTypeBuilder<ProhibitedTermHistory> builder)
    {
        builder.ToTable("prohibited_term_history");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Action).HasMaxLength(30);
        builder.Property(x => x.SnapshotJson).HasColumnType("jsonb");
        builder.HasIndex(x => new { x.TermId, x.Version });
    }
}

internal sealed class ModerationCaseConfiguration : IEntityTypeConfiguration<ModerationCase>
{
    public void Configure(EntityTypeBuilder<ModerationCase> builder)
    {
        builder.ToTable("moderation_cases");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.TargetType).HasMaxLength(30);
        builder.Property(x => x.Source).HasMaxLength(40);
        builder.Property(x => x.RuleCode).HasMaxLength(60);
        builder.Property(x => x.Summary).HasMaxLength(400);
        builder.Property(x => x.EvidenceJson).HasColumnType("jsonb");
        builder.Property(x => x.Priority).HasConversion<string>().HasMaxLength(16);
        builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
        builder.HasIndex(x => new { x.Status, x.SlaDueAt });
        builder.HasIndex(x => new { x.TargetType, x.TargetId, x.Status });
    }
}

internal sealed class ModerationDecisionConfiguration : IEntityTypeConfiguration<ModerationDecision>
{
    public void Configure(EntityTypeBuilder<ModerationDecision> builder)
    {
        builder.ToTable("moderation_decisions");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.TargetType).HasMaxLength(30);
        builder.Property(x => x.Action).HasMaxLength(40);
        builder.Property(x => x.RuleCode).HasMaxLength(60);
        builder.Property(x => x.Reason).HasMaxLength(400);
        builder.Property(x => x.EvidenceJson).HasColumnType("jsonb");
        builder.HasIndex(x => new { x.TargetType, x.TargetId, x.DecidedAt });
    }
}

internal sealed class TrustReportConfiguration : IEntityTypeConfiguration<TrustReport>
{
    public void Configure(EntityTypeBuilder<TrustReport> builder)
    {
        builder.ToTable("reports");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.TargetType).HasMaxLength(30);
        builder.Property(x => x.Reason).HasMaxLength(40);
        builder.Property(x => x.Details).HasMaxLength(500);
        builder.Property(x => x.Status).HasMaxLength(20);
        builder.HasIndex(x => new { x.TargetType, x.TargetId, x.ReporterAccountId }).IsUnique();
        builder.HasIndex(x => new { x.TargetType, x.TargetId });
    }
}

internal sealed class ModerationAppealConfiguration : IEntityTypeConfiguration<ModerationAppeal>
{
    public void Configure(EntityTypeBuilder<ModerationAppeal> builder)
    {
        builder.ToTable("appeals");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.TargetType).HasMaxLength(30);
        builder.Property(x => x.Justification).HasMaxLength(1000);
        builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
        builder.Property(x => x.ResolutionNote).HasMaxLength(400);
        builder.HasIndex(x => new { x.Status, x.CreatedAt });
        builder.HasIndex(x => new { x.AccountId, x.CreatedAt });
    }
}

internal sealed class AccountSanctionConfiguration : IEntityTypeConfiguration<AccountSanction>
{
    public void Configure(EntityTypeBuilder<AccountSanction> builder)
    {
        builder.ToTable("account_sanctions");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Kind).HasConversion<string>().HasMaxLength(20);
        builder.Property(x => x.Reason).HasMaxLength(400);
        builder.HasIndex(x => new { x.AccountId, x.Active });
    }
}

internal sealed class BanIdentifierConfiguration : IEntityTypeConfiguration<BanIdentifier>
{
    public void Configure(EntityTypeBuilder<BanIdentifier> builder)
    {
        builder.ToTable("ban_identifiers");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Kind).HasConversion<string>().HasMaxLength(16);
        builder.Property(x => x.ValueHash).HasMaxLength(64);
        builder.HasIndex(x => new { x.Kind, x.ValueHash }).IsUnique();
    }
}

internal sealed class RiskSignalConfiguration : IEntityTypeConfiguration<RiskSignal>
{
    public void Configure(EntityTypeBuilder<RiskSignal> builder)
    {
        builder.ToTable("risk_signals");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Kind).HasMaxLength(60);
        builder.Property(x => x.Severity).HasMaxLength(16);
        builder.Property(x => x.DetailsJson).HasColumnType("jsonb");
        builder.HasIndex(x => new { x.AccountId, x.OccurredAt });
    }
}

internal sealed class TrustDbContextDesignFactory : IDesignTimeDbContextFactory<TrustDbContext>
{
    public TrustDbContext CreateDbContext(string[] args)
    {
        var services = new ServiceCollection().AddMarketInfrastructure().BuildServiceProvider();
        var options = new DbContextOptionsBuilder<TrustDbContext>()
            .UseNpgsql("Host=localhost;Database=mawi_market", o => o.MigrationsHistoryTable("__ef_migrations_history", TrustModuleInfo.Schema).UseNetTopologySuite())
            .UseSnakeCaseNamingConvention()
            .Options;
        return new TrustDbContext(options, services);
    }
}
