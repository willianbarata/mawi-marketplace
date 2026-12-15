using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.Extensions.DependencyInjection;
using Mawi.Market.Infrastructure;
using Mawi.Market.Infrastructure.Persistence;
using Mawi.Market.Modules.Taxonomy.Application;
using Mawi.Market.Modules.Taxonomy.Contracts;
using Mawi.Market.Modules.Taxonomy.Domain;

namespace Mawi.Market.Modules.Taxonomy.Infrastructure.Persistence;

/// <summary>Schema "taxonomy" (SPEC-TAX-001 §6.4): dado da plataforma, sem dono de vendedor.</summary>
public sealed class TaxonomyDbContext(DbContextOptions<TaxonomyDbContext> options, IServiceProvider services)
    : ModuleDbContext(options, services)
{
    public override string Schema => TaxonomyModuleInfo.Schema;

    public DbSet<Category> Categories => Set<Category>();

    public DbSet<CategoryRuleChange> RuleChanges => Set<CategoryRuleChange>();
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
}

internal sealed class CategoryConfiguration : IEntityTypeConfiguration<Category>
{
    public void Configure(EntityTypeBuilder<Category> builder)
    {
        builder.ToTable("categories");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Vertical).HasMaxLength(20);
        builder.Property(x => x.Path).HasMaxLength(120);
        builder.Property(x => x.Name).HasMaxLength(60);
        builder.Property(x => x.Slug).HasMaxLength(80);
        builder.Property(x => x.Icon).HasMaxLength(40);
        builder.Property(x => x.OwnRules)
            .HasConversion(v => JsonValue<CategoryRules>.Write(v), s => JsonValue<CategoryRules>.Read(s), JsonValue<CategoryRules>.Comparer)
            .HasColumnType("jsonb");
        builder.Property(x => x.Rules)
            .HasConversion(v => JsonValue<CategoryRules>.Write(v), s => JsonValue<CategoryRules>.Read(s), JsonValue<CategoryRules>.Comparer)
            .HasColumnType("jsonb");
        builder.Property(x => x.OwnAttributes)
            .HasConversion(v => JsonValue<List<CategoryAttribute>>.Write(v), s => JsonValue<List<CategoryAttribute>>.Read(s), JsonValue<List<CategoryAttribute>>.Comparer)
            .HasColumnType("jsonb");
        builder.HasIndex(x => new { x.Vertical, x.Slug }).IsUnique();
        builder.HasIndex(x => x.Path);
        builder.HasIndex(x => x.ParentId);
    }
}

internal sealed class CategoryRuleChangeConfiguration : IEntityTypeConfiguration<CategoryRuleChange>
{
    public void Configure(EntityTypeBuilder<CategoryRuleChange> builder)
    {
        builder.ToTable("category_rule_changes");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever();
        builder.Property(x => x.Kind).HasMaxLength(20);
        builder.Property(x => x.Before).HasColumnType("jsonb");
        builder.Property(x => x.After).HasColumnType("jsonb");
        builder.HasIndex(x => new { x.CategoryId, x.ChangedAt });
    }
}

internal sealed class TaxonomyStore(TaxonomyDbContext db) : ITaxonomyStore
{
    public Task<Category?> GetAsync(Guid id, CancellationToken cancellationToken) => db.Categories.SingleOrDefaultAsync(c => c.Id == id, cancellationToken);

    public async Task<IReadOnlyList<Category>> ListAsync(string vertical, CancellationToken cancellationToken) =>
        await db.Categories.Where(c => c.Vertical == vertical).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<Category>> SubtreeAsync(Category root, CancellationToken cancellationToken)
    {
        var prefix = root.Path + "/";
        var descendants = await db.Categories.Where(c => c.Path.StartsWith(prefix)).ToListAsync(cancellationToken);
        return [root, .. descendants.Where(c => c.Id != root.Id)];
    }

    public async Task<IReadOnlyList<Category>> AncestorsAsync(Category category, CancellationToken cancellationToken)
    {
        var ids = category.Path.Split('/').Select(Guid.Parse).Where(id => id != category.Id).ToList();
        var found = await db.Categories.Where(c => ids.Contains(c.Id)).ToListAsync(cancellationToken);
        return found.OrderBy(c => c.Depth).ToList();
    }

    public Task<bool> SlugTakenAsync(string vertical, string slug, Guid? exceptId, CancellationToken cancellationToken) =>
        db.Categories.AnyAsync(c => c.Vertical == vertical && c.Slug == slug && c.Id != exceptId, cancellationToken);

    public async Task<int> NextPositionAsync(string vertical, Guid? parentId, CancellationToken cancellationToken) =>
        (await db.Categories.Where(c => c.Vertical == vertical && c.ParentId == parentId).MaxAsync(c => (int?)c.Position, cancellationToken) ?? -1) + 1;

    public async Task<IReadOnlyList<CategoryRuleChange>> HistoryAsync(Guid categoryId, CancellationToken cancellationToken) =>
        await db.RuleChanges.Where(h => h.CategoryId == categoryId).ToListAsync(cancellationToken);

    public void Add(Category category) => db.Categories.Add(category);

    public void Remove(Category category) => db.Categories.Remove(category);

    public void Add(CategoryRuleChange change) => db.RuleChanges.Add(change);

    public Task SaveChangesAsync(CancellationToken cancellationToken) => db.SaveChangesAsync(cancellationToken);
}

internal sealed class TaxonomyDbContextDesignFactory : IDesignTimeDbContextFactory<TaxonomyDbContext>
{
    public TaxonomyDbContext CreateDbContext(string[] args)
    {
        var services = new ServiceCollection().AddMarketInfrastructure().BuildServiceProvider();
        var options = new DbContextOptionsBuilder<TaxonomyDbContext>()
            .UseNpgsql("Host=localhost;Database=mawi_market", o => o.MigrationsHistoryTable("__ef_migrations_history", TaxonomyModuleInfo.Schema).UseNetTopologySuite())
            .UseSnakeCaseNamingConvention()
            .Options;
        return new TaxonomyDbContext(options, services);
    }
}
