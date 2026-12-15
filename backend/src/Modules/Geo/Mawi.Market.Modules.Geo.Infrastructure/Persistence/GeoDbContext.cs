using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.Extensions.DependencyInjection;
using Mawi.Market.Infrastructure;
using Mawi.Market.Infrastructure.Persistence;
using Mawi.Market.Modules.Geo.Application;
using Mawi.Market.Modules.Geo.Contracts;
using Mawi.Market.Modules.Geo.Domain;
using NetTopologySuite.Geometries;

namespace Mawi.Market.Modules.Geo.Infrastructure.Persistence;

/// <summary>Schema "geo" (SPEC-GEO-001 §6.4). Geometrias em SRID 4326 com índice GiST (CA-GEO-04).</summary>
public sealed class GeoDbContext(DbContextOptions<GeoDbContext> options, IServiceProvider services)
    : ModuleDbContext(options, services)
{
    public override string Schema => GeoModuleInfo.Schema;

    public DbSet<ServiceCity> Cities => Set<ServiceCity>();

    public DbSet<Neighborhood> Neighborhoods => Set<Neighborhood>();

    public DbSet<SavedAddress> Addresses => Set<SavedAddress>();

    public DbSet<DeliveryArea> DeliveryAreas => Set<DeliveryArea>();

    public DbSet<DeliveryBand> DeliveryBands => Set<DeliveryBand>();

    public DbSet<WaitlistEntry> Waitlist => Set<WaitlistEntry>();

    public DbSet<GeocodeCacheEntry> GeocodeCache => Set<GeocodeCacheEntry>();
}

/// <summary>Cache de geocodificação por 30 dias (§6.5): a mesma busca não paga o provedor de novo.</summary>
public sealed class GeocodeCacheEntry
{
    public string Query { get; set; } = string.Empty;

    public double? Latitude { get; set; }

    public double? Longitude { get; set; }

    public DateTimeOffset CachedAt { get; set; }
}

internal sealed class CityConfiguration : IEntityTypeConfiguration<ServiceCity>
{
    public void Configure(EntityTypeBuilder<ServiceCity> builder)
    {
        builder.ToTable("cities");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Name).HasMaxLength(80);
        builder.Property(x => x.State).HasMaxLength(2);
        builder.Property(x => x.IbgeCode).HasMaxLength(7);
        builder.Property(x => x.Key).HasMaxLength(90);
        builder.Property(x => x.TimeZone).HasMaxLength(40);
        builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
        builder.Property(x => x.Center).HasColumnType("geometry(Point,4326)");
        builder.Property(x => x.Boundary).HasColumnType("geometry(MultiPolygon,4326)");
        builder.HasIndex(x => x.Key).IsUnique();
        builder.HasIndex(x => x.IbgeCode).IsUnique();
        builder.HasIndex(x => x.Boundary).HasMethod("gist");
    }
}

internal sealed class NeighborhoodConfiguration : IEntityTypeConfiguration<Neighborhood>
{
    public void Configure(EntityTypeBuilder<Neighborhood> builder)
    {
        builder.ToTable("neighborhoods");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Name).HasMaxLength(100);
        builder.Property(x => x.Area).HasColumnType("geometry(MultiPolygon,4326)");
        builder.HasIndex(x => x.CityId);
        builder.HasIndex(x => x.Area).HasMethod("gist");
    }
}

internal sealed class AddressConfiguration : IEntityTypeConfiguration<SavedAddress>
{
    public void Configure(EntityTypeBuilder<SavedAddress> builder)
    {
        builder.ToTable("addresses");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Label).HasMaxLength(40);
        builder.Property(x => x.ZipCode).HasMaxLength(8);
        builder.Property(x => x.Street).HasMaxLength(150);
        builder.Property(x => x.Number).HasMaxLength(20);
        builder.Property(x => x.Complement).HasMaxLength(100);
        builder.Property(x => x.Reference).HasMaxLength(200);
        builder.Property(x => x.District).HasMaxLength(100);
        builder.Property(x => x.City).HasMaxLength(100);
        builder.Property(x => x.State).HasMaxLength(2);
        builder.Property(x => x.Location).HasColumnType("geometry(Point,4326)");
        builder.HasIndex(x => x.AccountId);
        builder.HasIndex(x => x.Location).HasMethod("gist");
    }
}

internal sealed class DeliveryAreaConfiguration : IEntityTypeConfiguration<DeliveryArea>
{
    public void Configure(EntityTypeBuilder<DeliveryArea> builder)
    {
        builder.ToTable("delivery_areas");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Origin).HasColumnType("geometry(Point,4326)");
        builder.HasIndex(x => x.SellerId).IsUnique();
        builder.HasMany(x => x.Bands).WithOne().HasForeignKey(b => b.AreaId).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(x => x.Bands).HasField("_bands").UsePropertyAccessMode(PropertyAccessMode.Field).AutoInclude();
    }
}

internal sealed class DeliveryBandConfiguration : IEntityTypeConfiguration<DeliveryBand>
{
    public void Configure(EntityTypeBuilder<DeliveryBand> builder)
    {
        builder.ToTable("delivery_bands");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever();
        builder.Property(x => x.Kind).HasConversion<string>().HasMaxLength(20);
        builder.Property(x => x.Area).HasColumnType("geometry(MultiPolygon,4326)");
        builder.HasIndex(x => x.SellerId);
        builder.HasIndex(x => x.Area).HasMethod("gist");
    }
}

internal sealed class WaitlistConfiguration : IEntityTypeConfiguration<WaitlistEntry>
{
    public void Configure(EntityTypeBuilder<WaitlistEntry> builder)
    {
        builder.ToTable("waitlist");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.CityName).HasMaxLength(80);
        builder.Property(x => x.State).HasMaxLength(2);
        builder.Property(x => x.Contact).HasMaxLength(254);
        builder.Property(x => x.Consent).HasMaxLength(30);
        builder.Property(x => x.OptOutToken).HasMaxLength(32);
        builder.HasIndex(x => x.OptOutToken).IsUnique();
        builder.HasIndex(x => new { x.Contact, x.CityId });
    }
}

internal sealed class GeocodeCacheConfiguration : IEntityTypeConfiguration<GeocodeCacheEntry>
{
    public void Configure(EntityTypeBuilder<GeocodeCacheEntry> builder)
    {
        builder.ToTable("geocode_cache");
        builder.HasKey(x => x.Query);
        builder.Property(x => x.Query).HasMaxLength(400);
    }
}

internal sealed class GeoStore(GeoDbContext db) : IGeoStore
{
    public Task<ServiceCity?> GetCityAsync(Guid id, CancellationToken cancellationToken) => db.Cities.SingleOrDefaultAsync(c => c.Id == id, cancellationToken);

    public Task<ServiceCity?> FindCityByKeyAsync(string key, CancellationToken cancellationToken) => db.Cities.SingleOrDefaultAsync(c => c.Key == key, cancellationToken);

    public Task<bool> CityExistsAsync(string key, string ibgeCode, CancellationToken cancellationToken) =>
        db.Cities.AnyAsync(c => c.Key == key || c.IbgeCode == ibgeCode, cancellationToken);

    public async Task<IReadOnlyList<ServiceCity>> ListCitiesAsync(CancellationToken cancellationToken) => await db.Cities.ToListAsync(cancellationToken);

    public Task<ServiceCity?> ResolveCityAsync(Point point, CancellationToken cancellationToken) =>
        db.Cities.Where(c => c.Boundary.Contains(point)).OrderBy(c => c.Center.Distance(point)).FirstOrDefaultAsync(cancellationToken);

    public void Add(ServiceCity city) => db.Cities.Add(city);

    public async Task<IReadOnlyList<Neighborhood>> ListNeighborhoodsAsync(Guid cityId, CancellationToken cancellationToken) =>
        await db.Neighborhoods.Where(n => n.CityId == cityId).ToListAsync(cancellationToken);

    public void Add(Neighborhood neighborhood) => db.Neighborhoods.Add(neighborhood);

    public void Remove(Neighborhood neighborhood) => db.Neighborhoods.Remove(neighborhood);

    public async Task<IReadOnlyList<SavedAddress>> ListAddressesAsync(Guid accountId, CancellationToken cancellationToken) =>
        await db.Addresses.Where(a => a.AccountId == accountId).OrderBy(a => a.CreatedAt).ToListAsync(cancellationToken);

    public Task<SavedAddress?> GetAddressAsync(Guid id, Guid accountId, CancellationToken cancellationToken) =>
        db.Addresses.SingleOrDefaultAsync(a => a.Id == id && a.AccountId == accountId, cancellationToken);

    public void Add(SavedAddress address) => db.Addresses.Add(address);

    public void Remove(SavedAddress address) => db.Addresses.Remove(address);

    public Task<DeliveryArea?> GetMyAreaAsync(CancellationToken cancellationToken) => db.DeliveryAreas.SingleOrDefaultAsync(cancellationToken);

    public void Add(DeliveryArea area) => db.DeliveryAreas.Add(area);

    // Leituras entre lojas (cotação e busca): sem o filtro por vendedor, de forma explícita e revisada.
    public Task<DeliveryBand?> BestBandAsync(Guid sellerId, Point point, CancellationToken cancellationToken) =>
        db.DeliveryBands.IgnoreQueryFilters()
            .Where(b => b.SellerId == sellerId && b.Area.Contains(point))
            .OrderBy(b => b.FeeCents)
            .ThenBy(b => b.EtaMinutes)
            .FirstOrDefaultAsync(cancellationToken);

    public Task<Point?> OriginOfAsync(Guid sellerId, CancellationToken cancellationToken) =>
        db.DeliveryAreas.IgnoreQueryFilters().Where(a => a.SellerId == sellerId).Select(a => a.Origin).FirstOrDefaultAsync(cancellationToken);

    public async Task<IReadOnlyList<Guid>> SellersDeliveringToAsync(Point point, CancellationToken cancellationToken) =>
        await db.DeliveryBands.IgnoreQueryFilters().Where(b => b.Area.Contains(point)).Select(b => b.SellerId).Distinct().ToListAsync(cancellationToken);

    public Task<WaitlistEntry?> FindWaitlistAsync(string contact, Guid? cityId, string? cityName, CancellationToken cancellationToken) =>
        db.Waitlist.FirstOrDefaultAsync(w => w.Contact == contact && w.CityId == cityId && w.CityName == cityName && w.OptedOutAt == null, cancellationToken);

    public Task<WaitlistEntry?> FindWaitlistByTokenAsync(string token, CancellationToken cancellationToken) =>
        db.Waitlist.SingleOrDefaultAsync(w => w.OptOutToken == token, cancellationToken);

    public void Add(WaitlistEntry entry) => db.Waitlist.Add(entry);

    public Task SaveChangesAsync(CancellationToken cancellationToken) => db.SaveChangesAsync(cancellationToken);
}

internal sealed class GeoDbContextDesignFactory : IDesignTimeDbContextFactory<GeoDbContext>
{
    public GeoDbContext CreateDbContext(string[] args)
    {
        var services = new ServiceCollection().AddMarketInfrastructure().BuildServiceProvider();
        var options = new DbContextOptionsBuilder<GeoDbContext>()
            .UseNpgsql("Host=localhost;Database=mawi_market", o => o.MigrationsHistoryTable("__ef_migrations_history", GeoModuleInfo.Schema).UseNetTopologySuite())
            .UseSnakeCaseNamingConvention()
            .Options;
        return new GeoDbContext(options, services);
    }
}
