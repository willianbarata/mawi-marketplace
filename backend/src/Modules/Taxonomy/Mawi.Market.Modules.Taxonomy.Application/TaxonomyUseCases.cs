using System.Globalization;
using System.Text.Json;
using Mawi.Market.Application.Abstractions;
using Mawi.Market.Application.Events;
using Mawi.Market.Application.Messaging;
using Mawi.Market.Modules.Sellers.Contracts;
using Mawi.Market.Modules.Taxonomy.Contracts;
using Mawi.Market.Modules.Taxonomy.Domain;
using Mawi.Market.SharedKernel.Results;
using Mawi.Market.SharedKernel.Time;

namespace Mawi.Market.Modules.Taxonomy.Application;

// ---------- Portas ----------

public interface ITaxonomyStore
{
    Task<Category?> GetAsync(Guid id, CancellationToken cancellationToken);

    Task<IReadOnlyList<Category>> ListAsync(string vertical, CancellationToken cancellationToken);

    /// <summary>Categoria e todas as descendentes (pelo caminho materializado).</summary>
    Task<IReadOnlyList<Category>> SubtreeAsync(Category root, CancellationToken cancellationToken);

    /// <summary>Ancestrais, da raiz até a mãe.</summary>
    Task<IReadOnlyList<Category>> AncestorsAsync(Category category, CancellationToken cancellationToken);

    Task<bool> SlugTakenAsync(string vertical, string slug, Guid? exceptId, CancellationToken cancellationToken);

    Task<int> NextPositionAsync(string vertical, Guid? parentId, CancellationToken cancellationToken);

    Task<IReadOnlyList<CategoryRuleChange>> HistoryAsync(Guid categoryId, CancellationToken cancellationToken);

    void Add(Category category);

    void Remove(Category category);

    void Add(CategoryRuleChange change);

    Task SaveChangesAsync(CancellationToken cancellationToken);
}

// ---------- DTOs ----------

/// <summary>Regras como a tela as edita. Horário em "HH:mm" (hora local da cidade da loja).</summary>
public sealed record RulesDto(IReadOnlyList<string> RequiredLicenses, int? MinimumAge, bool Prohibited, string? SaleFrom, string? SaleTo);

public sealed record AttributeDto(string Key, string Label, string Type, IReadOnlyList<string> Options, bool Required);

/// <summary>Nó da árvore pública. <c>Attributes</c> já traz os herdados (o item da categoria preenche todos).</summary>
public sealed record CategoryNodeDto(Guid Id, string Name, string Slug, string? Icon, IReadOnlyList<AttributeDto> Attributes, IReadOnlyList<CategoryNodeDto> Children);

public sealed record AdminCategoryDto(
    Guid Id,
    Guid? ParentId,
    int Depth,
    string Vertical,
    string Name,
    string Slug,
    string? Icon,
    int Position,
    bool Hidden,
    RulesDto Rules,
    RulesDto InheritedRules,
    IReadOnlyList<AttributeDto> Attributes,
    IReadOnlyList<AttributeDto> InheritedAttributes);

public sealed record CategoryChangeDto(Guid? ChangedBy, DateTimeOffset ChangedAt, string Kind, string? Before, string? After);

/// <summary>Resultado da exclusão: sem uso some de vez; com itens ou filhas, só é ocultada (RN-TAX-05).</summary>
public sealed record DeleteCategoryResultDto(bool Deleted, bool Hidden);

internal static class TaxonomyMap
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static RulesDto Rules(CategoryRules r) =>
        new(r.RequiredLicenses, r.MinimumAge, r.Prohibited, r.SaleWindow?.From.ToString("HH:mm", CultureInfo.InvariantCulture), r.SaleWindow?.To.ToString("HH:mm", CultureInfo.InvariantCulture));

    public static Result<CategoryRules> Rules(RulesDto? dto)
    {
        if (dto is null)
        {
            return CategoryRules.None;
        }

        SaleWindow? window = null;
        if (dto.SaleFrom is not null || dto.SaleTo is not null)
        {
            if (!TimeOnly.TryParseExact(dto.SaleFrom, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var from)
                || !TimeOnly.TryParseExact(dto.SaleTo, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var to))
            {
                return TaxonomyErrors.InvalidRules;
            }

            window = new SaleWindow(from, to);
        }

        return new CategoryRules(dto.RequiredLicenses ?? [], dto.MinimumAge, dto.Prohibited, window);
    }

    public static AttributeDto Attribute(CategoryAttribute a) => new(a.Key, a.Label, a.Type, a.Options, a.Required);

    public static string ToJson(object value) => JsonSerializer.Serialize(value, Json);

    public static CategoryRulesRef RulesRef(CategoryRules r) => new(r.RequiredLicenses, r.MinimumAge, r.Prohibited, r.SaleWindow?.From, r.SaleWindow?.To);
}

// ---------- Público ----------

/// <summary>Árvore visível da vertical (RN-TAX-01): sem categorias ocultas nem as que estão debaixo delas.</summary>
public sealed record GetCategoryTreeQuery(string Vertical) : IQuery<IReadOnlyList<CategoryNodeDto>>;

internal sealed class GetCategoryTreeHandler(ITaxonomyStore store) : IQueryHandler<GetCategoryTreeQuery, IReadOnlyList<CategoryNodeDto>>
{
    public async Task<Result<IReadOnlyList<CategoryNodeDto>>> Handle(GetCategoryTreeQuery request, CancellationToken cancellationToken)
    {
        if (!Verticals.All.Contains(request.Vertical))
        {
            return TaxonomyErrors.InvalidVertical;
        }

        var visible = (await store.ListAsync(request.Vertical, cancellationToken)).Where(c => !c.Hidden).ToList();
        var byParent = visible.ToLookup(c => c.ParentId);
        IReadOnlyList<CategoryNodeDto> Build(Guid? parent, IReadOnlyList<AttributeDto> inherited) =>
            byParent[parent].OrderBy(c => c.Position).ThenBy(c => c.Name)
                .Select(c =>
                {
                    var attributes = inherited.Concat(c.OwnAttributes.Select(TaxonomyMap.Attribute)).ToList();
                    return new CategoryNodeDto(c.Id, c.Name, c.Slug, c.Icon, attributes, Build(c.Id, attributes));
                })
                .ToList();
        return Result.Success(Build(null, []));
    }
}

// ---------- Backoffice ----------

public sealed record ListCategoriesQuery(string Vertical) : IQuery<IReadOnlyList<AdminCategoryDto>>;

internal sealed class ListCategoriesHandler(ITaxonomyStore store) : IQueryHandler<ListCategoriesQuery, IReadOnlyList<AdminCategoryDto>>
{
    public async Task<Result<IReadOnlyList<AdminCategoryDto>>> Handle(ListCategoriesQuery request, CancellationToken cancellationToken)
    {
        if (!Verticals.All.Contains(request.Vertical))
        {
            return TaxonomyErrors.InvalidVertical;
        }

        var all = await store.ListAsync(request.Vertical, cancellationToken);
        var byId = all.ToDictionary(c => c.Id);
        return all
            .OrderBy(c => c.Path, StringComparer.Ordinal)
            .Select(c =>
            {
                var parent = c.ParentId is { } p && byId.TryGetValue(p, out var found) ? found : null;
                var inheritedAttributes = Ancestors(c, byId).SelectMany(a => a.OwnAttributes).Select(TaxonomyMap.Attribute).ToList();
                return new AdminCategoryDto(
                    c.Id, c.ParentId, c.Depth, c.Vertical, c.Name, c.Slug, c.Icon, c.Position, c.Hidden,
                    TaxonomyMap.Rules(c.Rules),
                    TaxonomyMap.Rules(parent?.Rules ?? CategoryRules.None),
                    c.OwnAttributes.Select(TaxonomyMap.Attribute).ToList(),
                    inheritedAttributes);
            })
            .ToList();
    }

    internal static IEnumerable<Category> Ancestors(Category c, IReadOnlyDictionary<Guid, Category> byId)
    {
        var chain = new List<Category>();
        var current = c.ParentId is { } id && byId.TryGetValue(id, out var p) ? p : null;
        while (current is not null)
        {
            chain.Insert(0, current);
            current = current.ParentId is { } next && byId.TryGetValue(next, out var q) ? q : null;
        }

        return chain;
    }
}

public sealed record CreateCategoryCommand(string Vertical, Guid? ParentId, string Name, string? Slug, string? Icon, RulesDto? Rules) : ICommand<AdminCategoryRefDto>;

public sealed record AdminCategoryRefDto(Guid Id);

internal sealed class CreateCategoryHandler(ITaxonomyStore store, ICurrentUser user, IClock clock) : ICommandHandler<CreateCategoryCommand, AdminCategoryRefDto>
{
    public async Task<Result<AdminCategoryRefDto>> Handle(CreateCategoryCommand request, CancellationToken cancellationToken)
    {
        Category? parent = null;
        if (request.ParentId is { } parentId && (parent = await store.GetAsync(parentId, cancellationToken)) is null)
        {
            return TaxonomyErrors.NotFound;
        }

        var rules = TaxonomyMap.Rules(request.Rules);
        if (rules.IsFailure)
        {
            return rules.Error;
        }

        var position = await store.NextPositionAsync(request.Vertical, request.ParentId, cancellationToken);
        var created = Category.Create(request.Vertical, parent, request.Name, request.Slug, request.Icon, position, rules.Value, LicenseTypes.All);
        if (created.IsFailure)
        {
            return created.Error;
        }

        var category = created.Value;
        if (await store.SlugTakenAsync(category.Vertical, category.Slug, null, cancellationToken))
        {
            return TaxonomyErrors.SlugTaken;
        }

        store.Add(category);
        store.Add(CategoryRuleChange.Create(category.Id, user.UserId, clock.UtcNow, "created", null, TaxonomyMap.ToJson(new { category.Name, rules = TaxonomyMap.Rules(category.Rules) })));
        await store.SaveChangesAsync(cancellationToken);
        return new AdminCategoryRefDto(category.Id);
    }
}

public sealed record UpdateCategoryCommand(Guid Id, string Name, string? Slug, string? Icon) : ICommand;

internal sealed class UpdateCategoryHandler(ITaxonomyStore store) : ICommandHandler<UpdateCategoryCommand>
{
    public async Task<Result> Handle(UpdateCategoryCommand request, CancellationToken cancellationToken)
    {
        var category = await store.GetAsync(request.Id, cancellationToken);
        if (category is null)
        {
            return TaxonomyErrors.NotFound;
        }

        var renamed = category.Rename(request.Name, request.Slug, request.Icon);
        if (renamed.IsFailure)
        {
            return renamed;
        }

        if (await store.SlugTakenAsync(category.Vertical, category.Slug, category.Id, cancellationToken))
        {
            return TaxonomyErrors.SlugTaken;
        }

        await store.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

/// <summary>Move a categoria (outra mãe e/ou posição). A subárvore vai junto e herda as regras da nova mãe.</summary>
public sealed record MoveCategoryCommand(Guid Id, Guid? ParentId, int Position) : ICommand;

internal sealed class MoveCategoryHandler(ITaxonomyStore store, IEventBus bus) : ICommandHandler<MoveCategoryCommand>
{
    public async Task<Result> Handle(MoveCategoryCommand request, CancellationToken cancellationToken)
    {
        var category = await store.GetAsync(request.Id, cancellationToken);
        if (category is null)
        {
            return TaxonomyErrors.NotFound;
        }

        Category? parent = null;
        if (request.ParentId is { } parentId && (parent = await store.GetAsync(parentId, cancellationToken)) is null)
        {
            return TaxonomyErrors.NotFound;
        }

        var subtree = await store.SubtreeAsync(category, cancellationToken);
        var height = subtree.Max(c => c.Depth) - category.Depth + 1;
        var moved = category.MoveTo(parent, request.Position, height);
        if (moved.IsFailure)
        {
            return moved;
        }

        var changed = RulePropagation.Rebuild(category, parent?.Rules ?? CategoryRules.None, subtree);
        await RulePropagation.Reorder(store, category, cancellationToken);
        if (changed.Count > 0)
        {
            bus.Publish(new CategoryRulesChangedIntegrationEvent(changed));
        }

        await store.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

internal static class RulePropagation
{
    /// <summary>Recalcula caminho, nível e regras da subárvore a partir da raiz dela; devolve as categorias cuja regra mudou.</summary>
    public static List<Guid> Rebuild(Category root, CategoryRules inherited, IReadOnlyList<Category> subtree)
    {
        var changed = new List<Guid>();
        if (root.Inherit(inherited))
        {
            changed.Add(root.Id);
        }

        var children = subtree.Where(c => c.Id != root.Id).ToLookup(c => c.ParentId);
        void Walk(Category parent)
        {
            foreach (var child in children[parent.Id])
            {
                child.Rebase(parent);
                if (child.Inherit(parent.Rules))
                {
                    changed.Add(child.Id);
                }

                Walk(child);
            }
        }

        Walk(root);
        return changed;
    }

    /// <summary>Abre espaço na posição pedida entre as irmãs (0, 1, 2...).</summary>
    public static async Task Reorder(ITaxonomyStore store, Category moved, CancellationToken cancellationToken)
    {
        var siblings = (await store.ListAsync(moved.Vertical, cancellationToken))
            .Where(c => c.ParentId == moved.ParentId && c.Id != moved.Id)
            .OrderBy(c => c.Position)
            .ThenBy(c => c.Name)
            .ToList();
        var index = Math.Clamp(moved.Position, 0, siblings.Count);
        siblings.Insert(index, moved);
        for (var i = 0; i < siblings.Count; i++)
        {
            siblings[i].Reposition(i);
        }
    }
}

/// <summary>Regras da categoria (CA-TAX-02, CA-TAX-03): versionadas e propagadas para a subárvore e para o catálogo.</summary>
public sealed record SetCategoryRulesCommand(Guid Id, RulesDto Rules) : ICommand;

internal sealed class SetCategoryRulesHandler(ITaxonomyStore store, ICurrentUser user, IClock clock, IEventBus bus) : ICommandHandler<SetCategoryRulesCommand>
{
    public async Task<Result> Handle(SetCategoryRulesCommand request, CancellationToken cancellationToken)
    {
        var category = await store.GetAsync(request.Id, cancellationToken);
        if (category is null)
        {
            return TaxonomyErrors.NotFound;
        }

        var rules = TaxonomyMap.Rules(request.Rules);
        if (rules.IsFailure)
        {
            return rules.Error;
        }

        var inherited = category.ParentId is { } parentId && await store.GetAsync(parentId, cancellationToken) is { } parent ? parent.Rules : CategoryRules.None;
        var before = TaxonomyMap.Rules(category.Rules);
        var set = category.SetRules(rules.Value, inherited, LicenseTypes.All);
        if (set.IsFailure)
        {
            return set;
        }

        var subtree = await store.SubtreeAsync(category, cancellationToken);
        var changed = RulePropagation.Rebuild(category, inherited, subtree);
        var after = TaxonomyMap.Rules(category.Rules);
        if (TaxonomyMap.ToJson(before) != TaxonomyMap.ToJson(after) && !changed.Contains(category.Id))
        {
            changed.Insert(0, category.Id);
        }

        store.Add(CategoryRuleChange.Create(category.Id, user.UserId, clock.UtcNow, "rules", TaxonomyMap.ToJson(before), TaxonomyMap.ToJson(after)));
        if (changed.Count > 0)
        {
            bus.Publish(new CategoryRulesChangedIntegrationEvent(changed));
        }

        await store.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

public sealed record SetCategoryAttributesCommand(Guid Id, IReadOnlyList<AttributeDto> Attributes) : ICommand;

internal sealed class SetCategoryAttributesHandler(ITaxonomyStore store, ICurrentUser user, IClock clock) : ICommandHandler<SetCategoryAttributesCommand>
{
    public async Task<Result> Handle(SetCategoryAttributesCommand request, CancellationToken cancellationToken)
    {
        var category = await store.GetAsync(request.Id, cancellationToken);
        if (category is null)
        {
            return TaxonomyErrors.NotFound;
        }

        var inheritedKeys = (await store.AncestorsAsync(category, cancellationToken)).SelectMany(a => a.OwnAttributes).Select(a => a.Key).ToHashSet();
        var before = category.OwnAttributes.Select(TaxonomyMap.Attribute).ToList();
        var set = category.SetAttributes(
            (request.Attributes ?? []).Select(a => new CategoryAttribute(a.Key?.Trim() ?? string.Empty, a.Label ?? string.Empty, a.Type ?? string.Empty, a.Options ?? [], a.Required)).ToList(),
            inheritedKeys);
        if (set.IsFailure)
        {
            return set;
        }

        store.Add(CategoryRuleChange.Create(category.Id, user.UserId, clock.UtcNow, "attributes", TaxonomyMap.ToJson(before), TaxonomyMap.ToJson(category.OwnAttributes.Select(TaxonomyMap.Attribute))));
        await store.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

/// <summary>CA-TAX-04: com itens (ou filhas) a categoria só é ocultada; sem uso, é apagada.</summary>
public sealed record DeleteCategoryCommand(Guid Id) : ICommand<DeleteCategoryResultDto>;

internal sealed class DeleteCategoryHandler(ITaxonomyStore store, IEnumerable<ICategoryUsage> usages, ICurrentUser user, IClock clock) : ICommandHandler<DeleteCategoryCommand, DeleteCategoryResultDto>
{
    public async Task<Result<DeleteCategoryResultDto>> Handle(DeleteCategoryCommand request, CancellationToken cancellationToken)
    {
        var category = await store.GetAsync(request.Id, cancellationToken);
        if (category is null)
        {
            return TaxonomyErrors.NotFound;
        }

        var subtree = await store.SubtreeAsync(category, cancellationToken);
        var ids = subtree.Select(c => c.Id).ToList();
        var inUse = subtree.Count > 1;
        foreach (var usage in usages)
        {
            inUse = inUse || await usage.IsInUseAsync(ids, cancellationToken);
        }

        if (inUse)
        {
            category.Hide();
            store.Add(CategoryRuleChange.Create(category.Id, user.UserId, clock.UtcNow, "hidden", null, null));
            await store.SaveChangesAsync(cancellationToken);
            return new DeleteCategoryResultDto(false, true);
        }

        store.Remove(category);
        await store.SaveChangesAsync(cancellationToken);
        return new DeleteCategoryResultDto(true, false);
    }
}

public sealed record SetCategoryVisibilityCommand(Guid Id, bool Hidden) : ICommand;

internal sealed class SetCategoryVisibilityHandler(ITaxonomyStore store, ICurrentUser user, IClock clock) : ICommandHandler<SetCategoryVisibilityCommand>
{
    public async Task<Result> Handle(SetCategoryVisibilityCommand request, CancellationToken cancellationToken)
    {
        var category = await store.GetAsync(request.Id, cancellationToken);
        if (category is null)
        {
            return TaxonomyErrors.NotFound;
        }

        if (request.Hidden)
        {
            category.Hide();
        }
        else
        {
            category.Show();
        }

        store.Add(CategoryRuleChange.Create(category.Id, user.UserId, clock.UtcNow, request.Hidden ? "hidden" : "shown", null, null));
        await store.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

public sealed record GetCategoryHistoryQuery(Guid Id) : IQuery<IReadOnlyList<CategoryChangeDto>>;

internal sealed class GetCategoryHistoryHandler(ITaxonomyStore store) : IQueryHandler<GetCategoryHistoryQuery, IReadOnlyList<CategoryChangeDto>>
{
    public async Task<Result<IReadOnlyList<CategoryChangeDto>>> Handle(GetCategoryHistoryQuery request, CancellationToken cancellationToken)
    {
        if (await store.GetAsync(request.Id, cancellationToken) is null)
        {
            return TaxonomyErrors.NotFound;
        }

        return (await store.HistoryAsync(request.Id, cancellationToken))
            .OrderByDescending(h => h.ChangedAt)
            .Select(h => new CategoryChangeDto(h.ChangedBy, h.ChangedAt, h.Kind, h.Before, h.After))
            .ToList();
    }
}

/// <summary>Leitura para outros módulos: regras e atributos efetivos.</summary>
internal sealed class CategoryDirectory(ITaxonomyStore store) : ICategoryDirectory
{
    public async Task<CategoryRef?> GetAsync(Guid categoryId, CancellationToken cancellationToken)
    {
        var category = await store.GetAsync(categoryId, cancellationToken);
        if (category is null)
        {
            return null;
        }

        var ancestors = await store.AncestorsAsync(category, cancellationToken);
        var attributes = ancestors.SelectMany(a => a.OwnAttributes).Concat(category.OwnAttributes)
            .Select(a => new CategoryAttributeRef(a.Key, a.Label, a.Type, a.Options, a.Required))
            .ToList();
        // Oculta na mãe esconde a filha.
        var hidden = category.Hidden || ancestors.Any(a => a.Hidden);
        var rootId = ancestors.OrderBy(a => a.Depth).FirstOrDefault()?.Id ?? category.Id;
        return new CategoryRef(category.Id, category.Vertical, category.Name, category.Slug, hidden, TaxonomyMap.RulesRef(category.Rules), attributes, category.ParentId, rootId);
    }

    public async Task<IReadOnlyList<CategoryRef>> ListByVerticalAsync(string vertical, CancellationToken cancellationToken)
    {
        var all = await store.ListAsync(vertical, cancellationToken);
        var byId = all.ToDictionary(c => c.Id);
        var result = new List<CategoryRef>(all.Count);
        foreach (var category in all)
        {
            var ancestorIds = category.Path.Split('/').Select(Guid.Parse).Where(id => id != category.Id);
            var ancestors = ancestorIds.Where(byId.ContainsKey).Select(id => byId[id]).OrderBy(a => a.Depth).ToList();
            var attributes = ancestors.SelectMany(a => a.OwnAttributes).Concat(category.OwnAttributes)
                .Select(a => new CategoryAttributeRef(a.Key, a.Label, a.Type, a.Options, a.Required))
                .ToList();
            var hidden = category.Hidden || ancestors.Any(a => a.Hidden);
            var rootId = ancestors.FirstOrDefault()?.Id ?? category.Id;
            result.Add(new CategoryRef(category.Id, category.Vertical, category.Name, category.Slug, hidden, TaxonomyMap.RulesRef(category.Rules), attributes, category.ParentId, rootId));
        }

        return result;
    }
}
