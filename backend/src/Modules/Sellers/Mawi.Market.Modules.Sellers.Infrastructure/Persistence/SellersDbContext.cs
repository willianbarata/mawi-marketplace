using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.Extensions.DependencyInjection;
using Mawi.Market.Infrastructure;
using Mawi.Market.Infrastructure.Persistence;
using Mawi.Market.Modules.Sellers.Contracts;
using Mawi.Market.Modules.Sellers.Domain;
using Mawi.Market.SharedKernel.ValueObjects;

namespace Mawi.Market.Modules.Sellers.Infrastructure.Persistence;

/// <summary>Schema "sellers" (SPEC-SEL-001 §6.4).</summary>
public sealed class SellersDbContext(DbContextOptions<SellersDbContext> options, IServiceProvider services)
    : ModuleDbContext(options, services), ISellersUnitOfWork
{
    public override string Schema => SellersModuleInfo.Schema;

    public DbSet<Seller> Sellers => Set<Seller>();

    public DbSet<Membership> Memberships => Set<Membership>();

    public DbSet<Invitation> Invitations => Set<Invitation>();

    public DbSet<License> Licenses => Set<License>();

    Task ISellersUnitOfWork.SaveChangesAsync(CancellationToken cancellationToken) => SaveChangesAsync(cancellationToken);

    protected override void BeforeConfigurations(ModelBuilder modelBuilder) => modelBuilder.Ignore<Address>();
}

/// <summary>Endereço da loja em jsonb (o VO tem construtor privado; volta pela mesma validação).</summary>
internal static class AddressJson
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    private sealed record Stored(string ZipCode, string Street, string Number, string? Complement, string District, string City, string State, string? Reference, string? CityIbgeCode, double? Latitude, double? Longitude);

    public static string Write(Address a) =>
        JsonSerializer.Serialize(new Stored(a.ZipCode, a.Street, a.Number, a.Complement, a.District, a.City, a.State, a.Reference, a.CityIbgeCode, a.Latitude, a.Longitude), Options);

    public static Address Read(string json)
    {
        var s = JsonSerializer.Deserialize<Stored>(json, Options)!;
        return Address.Create(s.ZipCode, s.Street, s.Number, s.District, s.City, s.State, s.Complement, s.Reference, s.CityIbgeCode, s.Latitude, s.Longitude).Value;
    }

    public static readonly ValueComparer<Address?> Comparer = new(
        (a, b) => (a == null && b == null) || (a != null && b != null && Write(a) == Write(b)),
        a => a == null ? 0 : Write(a).GetHashCode(StringComparison.Ordinal),
        a => a);
}

/// <summary>Horário da loja em jsonb (SPEC-SEL-002 §6.4).</summary>
internal static class HoursJson
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    public static string Write(OpeningHours h) => JsonSerializer.Serialize(h, Options);

    public static OpeningHours Read(string json) => JsonSerializer.Deserialize<OpeningHours>(json, Options)!;

    public static readonly ValueComparer<OpeningHours?> Comparer = new(
        (a, b) => (a == null && b == null) || (a != null && b != null && Write(a) == Write(b)),
        a => a == null ? 0 : Write(a).GetHashCode(StringComparison.Ordinal),
        a => a);
}

internal sealed class SellerConfiguration : IEntityTypeConfiguration<Seller>
{
    public void Configure(EntityTypeBuilder<Seller> builder)
    {
        builder.ToTable("sellers");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasConversion(id => id.Value, value => new SellerId(value));
        builder.Property(x => x.Cnpj).HasMaxLength(14).IsRequired();
        builder.Property(x => x.LegalName).HasMaxLength(200).IsRequired();
        builder.Property(x => x.TradeName).HasMaxLength(Seller.NameMaxLength).IsRequired();
        builder.Property(x => x.Cnae).HasMaxLength(10);
        builder.Property(x => x.Slug).HasMaxLength(100).IsRequired();
        builder.Property(x => x.PublicPhone).HasMaxLength(13);
        builder.Property(x => x.PayoutPixKey).HasMaxLength(77);
        builder.Property(x => x.LogoKey).HasMaxLength(200);
        builder.Property(x => x.LogoThumbKey).HasMaxLength(200);
        builder.Property(x => x.CoverKey).HasMaxLength(200);
        builder.Property(x => x.CoverThumbKey).HasMaxLength(200);
        builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
        builder.Property(x => x.Address)
            .HasConversion(a => a == null ? null : AddressJson.Write(a), s => s == null ? null : AddressJson.Read(s), AddressJson.Comparer)
            .HasColumnType("jsonb");
        builder.Property(x => x.OpeningHours)
            .HasConversion(h => h == null ? null : HoursJson.Write(h), s => s == null ? null : HoursJson.Read(s), HoursJson.Comparer)
            .HasColumnType("jsonb");
        builder.HasIndex(x => x.Cnpj).IsUnique();
        builder.HasIndex(x => x.Slug).IsUnique();
        builder.HasIndex(x => x.Status);

        builder.HasMany(x => x.Members).WithOne().HasForeignKey(x => x.SellerId).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(x => x.Members).HasField("_members").UsePropertyAccessMode(PropertyAccessMode.Field).AutoInclude();
        builder.HasMany(x => x.Invitations).WithOne().HasForeignKey(x => x.SellerId).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(x => x.Invitations).HasField("_invitations").UsePropertyAccessMode(PropertyAccessMode.Field).AutoInclude();
        builder.HasMany(x => x.Licenses).WithOne().HasForeignKey(x => x.SellerId).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(x => x.Licenses).HasField("_licenses").UsePropertyAccessMode(PropertyAccessMode.Field).AutoInclude();
        builder.HasMany(x => x.Decisions).WithOne().HasForeignKey(x => x.SellerId).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(x => x.Decisions).HasField("_decisions").UsePropertyAccessMode(PropertyAccessMode.Field).AutoInclude();
    }
}

internal sealed class MembershipConfiguration : IEntityTypeConfiguration<Membership>
{
    public void Configure(EntityTypeBuilder<Membership> builder)
    {
        builder.ToTable("memberships");
        builder.HasKey(x => new { x.SellerId, x.AccountId });
        builder.Property(x => x.SellerId).HasConversion(id => id.Value, value => new SellerId(value));
        builder.Property(x => x.Role).HasConversion<string>().HasMaxLength(20);
        builder.HasIndex(x => x.AccountId);
    }
}

internal sealed class InvitationConfiguration : IEntityTypeConfiguration<Invitation>
{
    public void Configure(EntityTypeBuilder<Invitation> builder)
    {
        builder.ToTable("invitations");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever();
        builder.Property(x => x.SellerId).HasConversion(id => id.Value, value => new SellerId(value));
        builder.Property(x => x.Phone).HasMaxLength(13).IsRequired();
        builder.Property(x => x.Role).HasConversion<string>().HasMaxLength(20);
        builder.HasIndex(x => x.Phone);
    }
}

internal sealed class LicenseConfiguration : IEntityTypeConfiguration<License>
{
    public void Configure(EntityTypeBuilder<License> builder)
    {
        builder.ToTable("licenses");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever();
        builder.Property(x => x.SellerId).HasConversion(id => id.Value, value => new SellerId(value));
        builder.Property(x => x.Type).HasMaxLength(40).IsRequired();
        builder.Property(x => x.Number).HasMaxLength(60).IsRequired();
        builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
        builder.Property(x => x.RejectionReason).HasMaxLength(Seller.ReasonMaxLength);
        builder.Property(x => x.DocumentKey).HasMaxLength(200);
        builder.Property(x => x.DocumentContentType).HasMaxLength(40);
        builder.HasIndex(x => new { x.Status, x.ValidUntil });
    }
}

internal sealed class ReviewDecisionConfiguration : IEntityTypeConfiguration<ReviewDecision>
{
    public void Configure(EntityTypeBuilder<ReviewDecision> builder)
    {
        builder.ToTable("review_decisions");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever();
        builder.Property(x => x.SellerId).HasConversion(id => id.Value, value => new SellerId(value));
        builder.Property(x => x.Decision).HasMaxLength(30).IsRequired();
        builder.Property(x => x.Reason).HasMaxLength(Seller.ReasonMaxLength + 120);
    }
}

internal sealed class SellerRepository(SellersDbContext db) : ISellerRepository
{
    public Task<Seller?> GetAsync(SellerId id, CancellationToken cancellationToken) =>
        db.Sellers.AsSplitQuery().SingleOrDefaultAsync(x => x.Id == id, cancellationToken);

    public Task<Seller?> FindBySlugAsync(string slug, CancellationToken cancellationToken) =>
        db.Sellers.AsSplitQuery().SingleOrDefaultAsync(x => x.Slug == slug, cancellationToken);

    public Task<bool> CnpjExistsAsync(string cnpj, CancellationToken cancellationToken) =>
        db.Sellers.AnyAsync(x => x.Cnpj == cnpj, cancellationToken);

    public async Task<IReadOnlyList<Seller>> ListForAccountAsync(Guid accountId, CancellationToken cancellationToken) =>
        await db.Sellers.AsSplitQuery().Where(s => s.Members.Any(m => m.AccountId == accountId)).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<Seller>> ListWithOpenInvitationsAsync(string phone, DateTimeOffset now, CancellationToken cancellationToken) =>
        await db.Sellers.AsSplitQuery()
            .Where(s => s.Invitations.Any(i => i.Phone == phone && i.AcceptedAt == null && i.RevokedAt == null && i.ExpiresAt > now))
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<Seller>> ListByStatusAsync(SellerStatus? status, CancellationToken cancellationToken) =>
        await db.Sellers.AsSplitQuery().Where(s => status == null || s.Status == status).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<Seller>> ListWithValidLicensesAsync(CancellationToken cancellationToken) =>
        await db.Sellers.AsSplitQuery().Where(s => s.Licenses.Any(l => l.Status == LicenseStatus.Valid)).ToListAsync(cancellationToken);

    public void Add(Seller seller) => db.Sellers.Add(seller);
}

/// <summary>Fábrica usada pelo "dotnet ef migrations add" (só gera o modelo).</summary>
internal sealed class SellersDbContextDesignFactory : IDesignTimeDbContextFactory<SellersDbContext>
{
    public SellersDbContext CreateDbContext(string[] args)
    {
        var services = new ServiceCollection().AddMarketInfrastructure().BuildServiceProvider();
        var options = new DbContextOptionsBuilder<SellersDbContext>()
            .UseNpgsql("Host=localhost;Database=mawi_market", o => o.MigrationsHistoryTable("__ef_migrations_history", SellersModuleInfo.Schema).UseNetTopologySuite())
            .UseSnakeCaseNamingConvention()
            .Options;
        return new SellersDbContext(options, services);
    }
}
