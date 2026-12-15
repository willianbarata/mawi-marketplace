using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.Extensions.DependencyInjection;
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
    public override string Schema => CatalogModuleInfo.Schema;

    public DbSet<Item> Items => Set<Item>();

    public DbSet<MenuSection> Sections => Set<MenuSection>();

    public DbSet<OptionGroup> OptionGroups => Set<OptionGroup>();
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
