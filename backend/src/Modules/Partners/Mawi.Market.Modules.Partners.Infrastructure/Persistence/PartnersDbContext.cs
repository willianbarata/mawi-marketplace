using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.Extensions.DependencyInjection;
using Mawi.Market.Infrastructure;
using Mawi.Market.Infrastructure.Persistence;
using Mawi.Market.Modules.Partners.Contracts;
using Mawi.Market.Modules.Partners.Domain;

namespace Mawi.Market.Modules.Partners.Infrastructure.Persistence;

/// <summary>Schema "partners" (SPEC-PRT-001 §6.4).</summary>
public sealed class PartnersDbContext(DbContextOptions<PartnersDbContext> options, IServiceProvider services)
    : ModuleDbContext(options, services)
{
    public override string Schema => PartnersModuleInfo.Schema;

    public DbSet<PartnerApplication> Applications => Set<PartnerApplication>();

    public DbSet<StoreConnection> Connections => Set<StoreConnection>();

    public DbSet<OAuthAuthorizationCode> AuthorizationCodes => Set<OAuthAuthorizationCode>();

    public DbSet<PartnerToken> Tokens => Set<PartnerToken>();

    public DbSet<WebhookDelivery> WebhookDeliveries => Set<WebhookDelivery>();
}

internal static class PartnerJson<T>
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

internal sealed class PartnerApplicationConfiguration : IEntityTypeConfiguration<PartnerApplication>
{
    public void Configure(EntityTypeBuilder<PartnerApplication> builder)
    {
        builder.ToTable("partner_applications");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Name).HasMaxLength(80);
        builder.Property(x => x.Slug).HasMaxLength(60);
        builder.Property(x => x.Description).HasMaxLength(400);
        builder.Property(x => x.ClientId).HasMaxLength(80);
        builder.Property(x => x.ClientSecretHash).HasMaxLength(200);
        builder.Property(x => x.WebhookUrl).HasMaxLength(500);
        builder.Property(x => x.WebhookSecret).HasMaxLength(120);
        builder.Property(x => x.PreviousWebhookSecret).HasMaxLength(120);
        PartnerJson<List<string>>.Map(builder.Property(x => x.RedirectUris));
        PartnerJson<List<string>>.Map(builder.Property(x => x.AllowedScopes));
        builder.HasIndex(x => x.Slug).IsUnique();
        builder.HasIndex(x => x.ClientId).IsUnique();
    }
}

internal sealed class StoreConnectionConfiguration : IEntityTypeConfiguration<StoreConnection>
{
    public void Configure(EntityTypeBuilder<StoreConnection> builder)
    {
        builder.ToTable("store_connections");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
        PartnerJson<List<string>>.Map(builder.Property(x => x.GrantedScopes));
        builder.HasIndex(x => new { x.ApplicationId, x.SellerId }).IsUnique();
        builder.HasIndex(x => new { x.SellerId, x.Status });
    }
}

internal sealed class OAuthAuthorizationCodeConfiguration : IEntityTypeConfiguration<OAuthAuthorizationCode>
{
    public void Configure(EntityTypeBuilder<OAuthAuthorizationCode> builder)
    {
        builder.ToTable("oauth_authorization_codes");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.CodeHash).HasMaxLength(64);
        builder.Property(x => x.RedirectUri).HasMaxLength(500);
        builder.Property(x => x.CodeChallenge).HasMaxLength(128);
        builder.Property(x => x.CodeChallengeMethod).HasMaxLength(10);
        PartnerJson<List<string>>.Map(builder.Property(x => x.Scopes));
        builder.HasIndex(x => x.CodeHash).IsUnique();
        builder.HasIndex(x => x.ExpiresAt);
    }
}

internal sealed class PartnerTokenConfiguration : IEntityTypeConfiguration<PartnerToken>
{
    public void Configure(EntityTypeBuilder<PartnerToken> builder)
    {
        builder.ToTable("partner_tokens");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.AccessTokenHash).HasMaxLength(64);
        builder.Property(x => x.RefreshTokenHash).HasMaxLength(64);
        PartnerJson<List<string>>.Map(builder.Property(x => x.Scopes));
        builder.HasIndex(x => x.AccessTokenHash).IsUnique();
        builder.HasIndex(x => x.RefreshTokenHash).IsUnique();
        builder.HasIndex(x => x.ConnectionId);
    }
}

internal sealed class WebhookDeliveryConfiguration : IEntityTypeConfiguration<WebhookDelivery>
{
    public void Configure(EntityTypeBuilder<WebhookDelivery> builder)
    {
        builder.ToTable("webhook_deliveries");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.EventType).HasMaxLength(60);
        builder.Property(x => x.TargetUrl).HasMaxLength(500);
        builder.Property(x => x.PayloadJson).HasColumnType("jsonb");
        builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
        builder.Property(x => x.LastError).HasMaxLength(300);
        PartnerJson<List<WebhookAttemptLog>>.Map(builder.Property(x => x.Attempts));
        builder.HasIndex(x => new { x.Status, x.NextAttemptAt });
        builder.HasIndex(x => new { x.SellerId, x.CreatedAt });
        builder.HasIndex(x => x.ReferenceOrderId);
    }
}

internal sealed class PartnersDbContextDesignFactory : IDesignTimeDbContextFactory<PartnersDbContext>
{
    public PartnersDbContext CreateDbContext(string[] args)
    {
        var services = new ServiceCollection().AddMarketInfrastructure().BuildServiceProvider();
        var options = new DbContextOptionsBuilder<PartnersDbContext>()
            .UseNpgsql("Host=localhost;Database=mawi_market", o => o.MigrationsHistoryTable("__ef_migrations_history", PartnersModuleInfo.Schema).UseNetTopologySuite())
            .UseSnakeCaseNamingConvention()
            .Options;
        return new PartnersDbContext(options, services);
    }
}
