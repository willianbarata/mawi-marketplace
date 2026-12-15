using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.Extensions.DependencyInjection;
using Mawi.Market.Application.Abstractions;
using Mawi.Market.Infrastructure;
using Mawi.Market.Infrastructure.Persistence;
using Mawi.Market.Modules.Catalog.Application;
using Mawi.Market.Modules.Catalog.Contracts;
using Mawi.Market.Modules.Catalog.Domain;

namespace Mawi.Market.Modules.Catalog.Infrastructure.Persistence;

/// <summary>Schema "catalog" (SPEC-CAT-001 §6.4): tudo com seller_id e filtro global de dono.</summary>
public sealed class CatalogDbContext(DbContextOptions<CatalogDbContext> options, IServiceProvider services)
    : ModuleDbContext(options, services)
{
    private readonly ISellerContext _seller = services.GetRequiredService<ISellerContext>();

    private Guid? ActiveSellerId => _seller.SellerId;

    public override string Schema => CatalogModuleInfo.Schema;

    public DbSet<Item> Items => Set<Item>();

    public DbSet<MenuSection> Sections => Set<MenuSection>();

    public DbSet<OptionGroup> OptionGroups => Set<OptionGroup>();

    public DbSet<Product> Products => Set<Product>();

    public DbSet<ProductVariant> ProductVariants => Set<ProductVariant>();

    public DbSet<VariantPriceHistory> VariantPriceHistory => Set<VariantPriceHistory>();

    public DbSet<StockReservation> StockReservations => Set<StockReservation>();

    public DbSet<StockAlert> StockAlerts => Set<StockAlert>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.Entity<ProductVariant>().HasQueryFilter(e => (Guid?)e.SellerId == ActiveSellerId);
        modelBuilder.Entity<VariantPriceHistory>().HasQueryFilter(e => (Guid?)e.SellerId == ActiveSellerId);
        modelBuilder.Entity<StockReservation>().HasQueryFilter(e => (Guid?)e.SellerId == ActiveSellerId);
        modelBuilder.Entity<StockAlert>().HasQueryFilter(e => (Guid?)e.SellerId == ActiveSellerId);
    }
}

/// <summary>Valor guardado em jsonb, comparado pelo próprio JSON.</summary>
internal static class JsonValue<T>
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

internal sealed class ItemConfiguration : IEntityTypeConfiguration<Item>
{
    public void Configure(EntityTypeBuilder<Item> builder)
    {
        builder.ToTable("items");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Name).HasMaxLength(80);
        builder.Property(x => x.Description).HasMaxLength(500);
        builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
        builder.Property(x => x.BlockReason).HasMaxLength(40);
        JsonValue<List<ItemSize>>.Map(builder.Property(x => x.Sizes));
        JsonValue<List<Guid>>.Map(builder.Property(x => x.OptionGroupIds));
        JsonValue<Dictionary<string, string>>.Map(builder.Property(x => x.Attributes));
        JsonValue<List<ItemPhoto>>.Map(builder.Property(x => x.Photos));
        builder.HasIndex(x => new { x.SellerId, x.SectionId, x.Position });
        builder.HasIndex(x => x.CategoryId);
    }
}

internal sealed class MenuSectionConfiguration : IEntityTypeConfiguration<MenuSection>
{
    public void Configure(EntityTypeBuilder<MenuSection> builder)
    {
        builder.ToTable("menu_sections");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Name).HasMaxLength(60);
        builder.HasIndex(x => new { x.SellerId, x.Position });
    }
}

internal sealed class OptionGroupConfiguration : IEntityTypeConfiguration<OptionGroup>
{
    public void Configure(EntityTypeBuilder<OptionGroup> builder)
    {
        builder.ToTable("option_groups");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Name).HasMaxLength(60);
        JsonValue<List<OptionChoice>>.Map(builder.Property(x => x.Options));
        builder.HasIndex(x => x.SellerId);
    }
}

internal sealed class ProductConfiguration : IEntityTypeConfiguration<Product>
{
    public void Configure(EntityTypeBuilder<Product> builder)
    {
        builder.ToTable("products");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever();
        builder.Property(x => x.Name).HasMaxLength(Product.NameMaxLength).IsRequired();
        builder.Property(x => x.Slug).HasMaxLength(140).IsRequired();
        builder.Property(x => x.Description).HasMaxLength(Product.DescriptionMaxLength);
        builder.Property(x => x.Brand).HasMaxLength(Product.BrandMaxLength);
        builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
        builder.Property(x => x.BlockReason).HasMaxLength(40);
        JsonValue<Dictionary<string, string>>.Map(builder.Property(x => x.Attributes));
        JsonValue<List<ItemPhoto>>.Map(builder.Property(x => x.Photos));
        builder.HasIndex(x => new { x.SellerId, x.Slug }).IsUnique();
        builder.HasIndex(x => new { x.SellerId, x.Status });
        builder.HasIndex(x => x.CategoryId);

        builder.HasMany(x => x.Variants).WithOne().HasForeignKey(v => v.ProductId).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(x => x.Variants).HasField("_variants").UsePropertyAccessMode(PropertyAccessMode.Field).AutoInclude();
    }
}

internal sealed class ProductVariantConfiguration : IEntityTypeConfiguration<ProductVariant>
{
    public void Configure(EntityTypeBuilder<ProductVariant> builder)
    {
        builder.ToTable("product_variants", t =>
        {
            t.HasCheckConstraint("ck_product_variants_stock_on_hand", "stock_on_hand >= 0");
            t.HasCheckConstraint("ck_product_variants_stock_reserved", "stock_reserved >= 0");
            t.HasCheckConstraint("ck_product_variants_stock_bounds", "stock_reserved <= stock_on_hand");
            t.HasCheckConstraint("ck_product_variants_price", "price_cents > 0");
        });
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever();
        builder.Property(x => x.Sku).HasMaxLength(ProductVariant.SkuMaxLength).IsRequired();
        builder.Property(x => x.NormalizedSku).HasMaxLength(ProductVariant.SkuMaxLength).IsRequired();
        builder.Property(x => x.Name).HasMaxLength(ProductVariant.NameMaxLength).IsRequired();
        builder.Property(x => x.Barcode).HasMaxLength(14);
        JsonValue<Dictionary<string, string>>.Map(builder.Property(x => x.Options));
        builder.HasIndex(x => new { x.SellerId, x.NormalizedSku }).IsUnique();
        builder.HasIndex(x => x.ProductId);
    }
}

internal sealed class VariantPriceHistoryConfiguration : IEntityTypeConfiguration<VariantPriceHistory>
{
    public void Configure(EntityTypeBuilder<VariantPriceHistory> builder)
    {
        builder.ToTable("variant_price_history");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever();
        builder.HasIndex(x => new { x.VariantId, x.RecordedAt });
        builder.HasIndex(x => x.SellerId);
    }
}

internal sealed class StockReservationConfiguration : IEntityTypeConfiguration<StockReservation>
{
    public void Configure(EntityTypeBuilder<StockReservation> builder)
    {
        builder.ToTable("stock_reservations");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever();
        builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
        builder.HasIndex(x => new { x.OrderId, x.VariantId }).IsUnique();
        builder.HasIndex(x => new { x.Status, x.ExpiresAt });
        builder.HasIndex(x => x.SellerId);
    }
}

internal sealed class StockAlertConfiguration : IEntityTypeConfiguration<StockAlert>
{
    public void Configure(EntityTypeBuilder<StockAlert> builder)
    {
        builder.ToTable("stock_alerts");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever();
        builder.HasIndex(x => new { x.VariantId, x.AccountId }).IsUnique().HasFilter("notified_at IS NULL");
        builder.HasIndex(x => x.SellerId);
    }
}

internal sealed class RetailCatalogStore(CatalogDbContext db) : IRetailCatalogStore
{
    public Task<Product?> GetProductAsync(Guid id, CancellationToken cancellationToken) =>
        db.Products.AsSplitQuery().SingleOrDefaultAsync(p => p.Id == id, cancellationToken);

    public async Task<IReadOnlyList<Product>> ListProductsAsync(CancellationToken cancellationToken) =>
        await db.Products.AsSplitQuery().ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<Product>> ProductsOfAnyAsync(Guid sellerId, CancellationToken cancellationToken) =>
        await db.Products.IgnoreQueryFilters().AsSplitQuery().Where(p => p.SellerId == sellerId).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<Product>> ProductsOfAnyByIdsAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
        await db.Products.IgnoreQueryFilters().AsNoTracking().AsSplitQuery().Where(p => ids.Contains(p.Id)).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<Product>> ProductsOfAnyInCategoriesAsync(IReadOnlyCollection<Guid> categoryIds, Guid? sellerId, CancellationToken cancellationToken) =>
        await db.Products.IgnoreQueryFilters().AsSplitQuery().Where(p => categoryIds.Contains(p.CategoryId) && (sellerId == null || p.SellerId == sellerId)).ToListAsync(cancellationToken);

    public Task<bool> AnyProductInCategoriesAsync(IReadOnlyCollection<Guid> categoryIds, CancellationToken cancellationToken) =>
        db.Products.IgnoreQueryFilters().AnyAsync(p => categoryIds.Contains(p.CategoryId), cancellationToken);

    public Task<bool> AnySkuExistsAsync(IReadOnlyCollection<string> normalizedSkus, Guid? excludeProductId, CancellationToken cancellationToken) =>
        db.ProductVariants.AnyAsync(v => normalizedSkus.Contains(v.NormalizedSku) && (excludeProductId == null || v.ProductId != excludeProductId), cancellationToken);

    public async Task<Product?> FindProductByVariantNormalizedSkuAsync(string normalizedSku, CancellationToken cancellationToken)
    {
        var productId = await db.ProductVariants
            .Where(v => v.NormalizedSku == normalizedSku)
            .Select(v => (Guid?)v.ProductId)
            .SingleOrDefaultAsync(cancellationToken);
        return productId is { } id ? await GetProductAsync(id, cancellationToken) : null;
    }

    public async Task<Dictionary<Guid, long>> MinRegularPricesSinceAsync(IReadOnlyCollection<Guid> variantIds, DateTimeOffset since, CancellationToken cancellationToken)
    {
        if (variantIds.Count == 0)
        {
            return new Dictionary<Guid, long>();
        }

        var rows = await db.VariantPriceHistory
            .Where(h => variantIds.Contains(h.VariantId) && h.RecordedAt >= since)
            .GroupBy(h => h.VariantId)
            .Select(g => new { VariantId = g.Key, MinPrice = g.Min(x => x.PriceCents) })
            .ToListAsync(cancellationToken);
        return rows.ToDictionary(r => r.VariantId, r => r.MinPrice);
    }

    public async Task<IReadOnlyList<StockAlert>> ListPendingAlertsForVariantAsync(Guid variantId, CancellationToken cancellationToken) =>
        await db.StockAlerts.Where(a => a.VariantId == variantId && a.NotifiedAt == null).ToListAsync(cancellationToken);

    public Task<bool> HasPendingAlertAsync(Guid variantId, Guid accountId, CancellationToken cancellationToken) =>
        db.StockAlerts.IgnoreQueryFilters().AnyAsync(a => a.VariantId == variantId && a.AccountId == accountId && a.NotifiedAt == null, cancellationToken);

    public Task<Product?> FindAnyProductByIdAsync(Guid productId, CancellationToken cancellationToken) =>
        db.Products.IgnoreQueryFilters().AsNoTracking().AsSplitQuery().SingleOrDefaultAsync(p => p.Id == productId, cancellationToken);

    public void Add(Product product) => db.Products.Add(product);

    public void Remove(Product product) => db.Products.Remove(product);

    public void Add(VariantPriceHistory entry) => db.VariantPriceHistory.Add(entry);

    public void Add(StockAlert alert) => db.StockAlerts.Add(alert);

    public Task SaveChangesAsync(CancellationToken cancellationToken) => db.SaveChangesAsync(cancellationToken);
}

internal sealed class CatalogStore(CatalogDbContext db) : ICatalogStore
{
    public Task<Item?> GetItemAsync(Guid id, CancellationToken cancellationToken) => db.Items.SingleOrDefaultAsync(i => i.Id == id, cancellationToken);

    public async Task<IReadOnlyList<Item>> ListItemsAsync(CancellationToken cancellationToken) => await db.Items.ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<MenuSection>> ListSectionsAsync(CancellationToken cancellationToken) => await db.Sections.ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<OptionGroup>> ListGroupsAsync(CancellationToken cancellationToken) => await db.OptionGroups.ToListAsync(cancellationToken);

    public Task<OptionGroup?> GetGroupAsync(Guid id, CancellationToken cancellationToken) => db.OptionGroups.SingleOrDefaultAsync(g => g.Id == id, cancellationToken);

    public Task<MenuSection?> GetSectionAsync(Guid id, CancellationToken cancellationToken) => db.Sections.SingleOrDefaultAsync(s => s.Id == id, cancellationToken);

    public async Task<(IReadOnlyList<MenuSection> Sections, IReadOnlyList<Item> Items, IReadOnlyList<OptionGroup> Groups)> MenuOfAnyAsync(Guid sellerId, CancellationToken cancellationToken)
    {
        var sections = await db.Sections.IgnoreQueryFilters().Where(s => s.SellerId == sellerId).ToListAsync(cancellationToken);
        var items = await db.Items.IgnoreQueryFilters().Where(i => i.SellerId == sellerId).ToListAsync(cancellationToken);
        var groups = await db.OptionGroups.IgnoreQueryFilters().Where(g => g.SellerId == sellerId).ToListAsync(cancellationToken);
        return (sections, items, groups);
    }

    public async Task<IReadOnlyList<Item>> ItemsOfAnyInCategoriesAsync(IReadOnlyCollection<Guid> categoryIds, Guid? sellerId, CancellationToken cancellationToken) =>
        await db.Items.IgnoreQueryFilters().Where(i => categoryIds.Contains(i.CategoryId) && (sellerId == null || i.SellerId == sellerId)).ToListAsync(cancellationToken);

    public Task<bool> AnyItemInCategoriesAsync(IReadOnlyCollection<Guid> categoryIds, CancellationToken cancellationToken) =>
        db.Items.IgnoreQueryFilters().AnyAsync(i => categoryIds.Contains(i.CategoryId), cancellationToken);

    public async Task<IReadOnlyList<Item>> ItemsOfAnyAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
        await db.Items.IgnoreQueryFilters().AsNoTracking().Where(i => ids.Contains(i.Id)).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<OptionGroup>> GroupsOfAnyAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
        await db.OptionGroups.IgnoreQueryFilters().AsNoTracking().Where(g => ids.Contains(g.Id)).ToListAsync(cancellationToken);

    public void Add(Item item) => db.Items.Add(item);

    public void Add(MenuSection section) => db.Sections.Add(section);

    public void Add(OptionGroup group) => db.OptionGroups.Add(group);

    public void Remove(Item item) => db.Items.Remove(item);

    public void Remove(MenuSection section) => db.Sections.Remove(section);

    public Task SaveChangesAsync(CancellationToken cancellationToken) => db.SaveChangesAsync(cancellationToken);
}

internal sealed class CatalogDbContextDesignFactory : IDesignTimeDbContextFactory<CatalogDbContext>
{
    public CatalogDbContext CreateDbContext(string[] args)
    {
        var services = new ServiceCollection().AddMarketInfrastructure().BuildServiceProvider();
        var options = new DbContextOptionsBuilder<CatalogDbContext>()
            .UseNpgsql("Host=localhost;Database=mawi_market", o => o.MigrationsHistoryTable("__ef_migrations_history", CatalogModuleInfo.Schema).UseNetTopologySuite())
            .UseSnakeCaseNamingConvention()
            .Options;
        return new CatalogDbContext(options, services);
    }
}
