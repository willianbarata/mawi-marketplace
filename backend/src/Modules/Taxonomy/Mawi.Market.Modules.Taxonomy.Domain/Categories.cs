using Mawi.Market.SharedKernel.Domain;
using Mawi.Market.SharedKernel.Results;
using Mawi.Market.SharedKernel.ValueObjects;

namespace Mawi.Market.Modules.Taxonomy.Domain;

public static class TaxonomyErrors
{
    public static readonly Error NotFound = Error.NotFound("taxonomy.category_not_found", "Categoria não encontrada.");
    public static readonly Error InvalidVertical = Error.Validation("taxonomy.vertical_invalid", "Vertical desconhecida.");
    public static readonly Error InvalidName = Error.Validation("taxonomy.name_invalid", "Nome com 2 a 60 caracteres.");
    public static readonly Error SlugTaken = Error.Conflict("taxonomy.slug_taken", "Já existe uma categoria com esse endereço (slug) nesta vertical.");
    public static readonly Error TooDeep = Error.Validation("taxonomy.too_deep", "A árvore tem no máximo 3 níveis.");
    public static readonly Error ParentMismatch = Error.Validation("taxonomy.parent_invalid", "A categoria-mãe precisa ser da mesma vertical e não pode ser a própria categoria nem uma filha dela.");
    public static readonly Error RuleCannotRelax = Error.Validation("taxonomy.rule_cannot_relax", "A subcategoria não pode afrouxar regra herdada da categoria-mãe.");
    public static readonly Error InvalidRules = Error.Validation("taxonomy.rules_invalid", "Regras inválidas: idade entre 1 e 99, horário HH:mm e licença conhecida.");
    public static readonly Error InvalidAttributes = Error.Validation("taxonomy.attributes_invalid", "Atributos inválidos: chave única, rótulo e, para lista, pelo menos uma opção.");
}

public static class Verticals
{
    public const string Delivery = "delivery";
    public const string Stores = "stores";
    public const string Classifieds = "classifieds";

    public static readonly IReadOnlyCollection<string> All = [Delivery, Stores, Classifieds];
}

/// <summary>Janela de venda permitida (horário local da cidade da loja), ex.: bebidas das 08:00 às 23:00.</summary>
public sealed record SaleWindow(TimeOnly From, TimeOnly To)
{
    public bool Contains(TimeOnly time) => From <= To ? time >= From && time <= To : time >= From || time <= To;

    /// <summary>Esta janela cabe dentro da outra (é igual ou mais restrita)?</summary>
    public bool IsWithin(SaleWindow other) =>
        other.From <= other.To && From <= To ? From >= other.From && To <= other.To : this == other;
}

/// <summary>
/// Regras legais da categoria (RN-TAX-02). Os filhos herdam e podem reforçar, nunca afrouxar.
/// <c>RequiredLicenses</c>: tipos de licença da loja (SPEC-SEL-001), todos exigidos.
/// </summary>
public sealed record CategoryRules(IReadOnlyList<string> RequiredLicenses, int? MinimumAge, bool Prohibited, SaleWindow? SaleWindow)
{
    public static readonly CategoryRules None = new([], null, false, null);

    /// <summary>Junta a regra herdada com a própria: vale sempre a mais restrita.</summary>
    public CategoryRules Merge(CategoryRules own) => new(
        [.. RequiredLicenses.Union(own.RequiredLicenses).Order(StringComparer.Ordinal)],
        MinimumAge is null ? own.MinimumAge : own.MinimumAge is null ? MinimumAge : Math.Max(MinimumAge.Value, own.MinimumAge.Value),
        Prohibited || own.Prohibited,
        SaleWindow is null ? own.SaleWindow : own.SaleWindow is { } w && w.IsWithin(SaleWindow) ? w : SaleWindow);

    /// <summary>A regra própria afrouxa alguma regra herdada?</summary>
    public bool IsRelaxedBy(CategoryRules own) =>
        RequiredLicenses.Except(own.RequiredLicenses).Any()
        || (MinimumAge is { } age && (own.MinimumAge is null || own.MinimumAge < age))
        || (Prohibited && !own.Prohibited)
        || (SaleWindow is { } window && (own.SaleWindow is null || !own.SaleWindow.IsWithin(window)));

    public bool IsValid(IReadOnlyCollection<string> knownLicenses) =>
        RequiredLicenses.All(knownLicenses.Contains)
        && MinimumAge is null or (>= 1 and <= 99);

    public CategoryRules Normalized() => this with { RequiredLicenses = [.. RequiredLicenses.Distinct().Order(StringComparer.Ordinal)] };
}

public static class AttributeTypes
{
    public const string Text = "text";
    public const string Number = "number";
    public const string List = "list";
    public const string Boolean = "boolean";

    public static readonly IReadOnlyCollection<string> All = [Text, Number, List, Boolean];
}

/// <summary>Atributo que o item da categoria preenche (RN-TAX-03), ex.: botijão → tipo (P13, P20, P45).</summary>
public sealed record CategoryAttribute(string Key, string Label, string Type, IReadOnlyList<string> Options, bool Required)
{
    public bool IsValid() =>
        Key.Length is >= 1 and <= 40 && Key.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '_')
        && Label.Trim().Length is >= 1 and <= 60
        && AttributeTypes.All.Contains(Type)
        && (Type != AttributeTypes.List || (Options.Count > 0 && Options.All(o => o.Trim().Length > 0)));
}

/// <summary>Categoria da plataforma (RN-TAX-01): árvore por vertical, até 3 níveis, caminho materializado.</summary>
public sealed class Category : AggregateRoot<Guid>
{
    public const int MaxDepth = 3;

    private Category()
    {
    }

    private Category(Guid id)
        : base(id)
    {
    }

    public string Vertical { get; private set; } = string.Empty;

    public Guid? ParentId { get; private set; }

    /// <summary>Ids da raiz até esta categoria, separados por "/" (subárvore = prefixo).</summary>
    public string Path { get; private set; } = string.Empty;

    public int Depth { get; private set; }

    public string Name { get; private set; } = string.Empty;

    public string Slug { get; private set; } = string.Empty;

    public string? Icon { get; private set; }

    public int Position { get; private set; }

    public bool Hidden { get; private set; }

    /// <summary>Regra definida nesta categoria.</summary>
    public CategoryRules OwnRules { get; private set; } = CategoryRules.None;

    /// <summary>Regra que vale (herdada + própria), materializada para leitura rápida.</summary>
    public CategoryRules Rules { get; private set; } = CategoryRules.None;

    public List<CategoryAttribute> OwnAttributes { get; private set; } = [];

    public static Result<Category> Create(string vertical, Category? parent, string name, string? slug, string? icon, int position, CategoryRules ownRules, IReadOnlyCollection<string> knownLicenses)
    {
        if (!Verticals.All.Contains(vertical))
        {
            return TaxonomyErrors.InvalidVertical;
        }

        name = name?.Trim() ?? string.Empty;
        if (name.Length is < 2 or > 60)
        {
            return TaxonomyErrors.InvalidName;
        }

        if (parent is not null && (parent.Vertical != vertical))
        {
            return TaxonomyErrors.ParentMismatch;
        }

        if ((parent?.Depth ?? 0) + 1 > MaxDepth)
        {
            return TaxonomyErrors.TooDeep;
        }

        ownRules = ownRules.Normalized();
        if (!ownRules.IsValid(knownLicenses))
        {
            return TaxonomyErrors.InvalidRules;
        }

        var category = new Category(Ids.New())
        {
            Vertical = vertical,
            ParentId = parent?.Id,
            Depth = (parent?.Depth ?? 0) + 1,
            Name = name,
            Slug = SlugOf(string.IsNullOrWhiteSpace(slug) ? name : slug),
            Icon = string.IsNullOrWhiteSpace(icon) ? null : icon.Trim(),
            Position = position,
            OwnRules = ownRules,
        };
        category.Path = parent is null ? category.Id.ToString() : $"{parent.Path}/{category.Id}";
        // CA-TAX-01: na criação a filha herda tudo da mãe (a regra própria só soma).
        category.Rules = (parent?.Rules ?? CategoryRules.None).Merge(ownRules);
        return category;
    }

    public static string SlugOf(string text) => Mawi.Market.SharedKernel.ValueObjects.Slug.From(text).Value;

    public Result Rename(string name, string? slug, string? icon)
    {
        name = name?.Trim() ?? string.Empty;
        if (name.Length is < 2 or > 60)
        {
            return TaxonomyErrors.InvalidName;
        }

        Name = name;
        Slug = SlugOf(string.IsNullOrWhiteSpace(slug) ? name : slug);
        Icon = string.IsNullOrWhiteSpace(icon) ? null : icon.Trim();
        return Result.Success();
    }

    /// <summary>
    /// Define as regras que valem nesta categoria (a tela mostra as herdadas já preenchidas).
    /// CA-TAX-02: tirar ou afrouxar uma regra herdada é recusado. Se a mãe afrouxar depois, a filha mantém o que definiu.
    /// </summary>
    public Result SetRules(CategoryRules rules, CategoryRules inherited, IReadOnlyCollection<string> knownLicenses)
    {
        rules = rules.Normalized();
        if (!rules.IsValid(knownLicenses))
        {
            return TaxonomyErrors.InvalidRules;
        }

        if (inherited.IsRelaxedBy(rules))
        {
            return TaxonomyErrors.RuleCannotRelax;
        }

        OwnRules = rules;
        Rules = inherited.Merge(rules);
        return Result.Success();
    }

    /// <summary>Recalcula a regra que vale depois de mudança na mãe (propagação na subárvore). Devolve se mudou.</summary>
    public bool Inherit(CategoryRules inherited)
    {
        var next = inherited.Merge(OwnRules);
        if (Same(next, Rules))
        {
            return false;
        }

        Rules = next;
        return true;
    }

    private static bool Same(CategoryRules a, CategoryRules b) =>
        a.RequiredLicenses.SequenceEqual(b.RequiredLicenses) && a.MinimumAge == b.MinimumAge && a.Prohibited == b.Prohibited && a.SaleWindow == b.SaleWindow;

    public Result SetAttributes(IReadOnlyList<CategoryAttribute> attributes, IReadOnlyCollection<string> inheritedKeys)
    {
        var keys = attributes.Select(a => a.Key).ToList();
        if (attributes.Any(a => !a.IsValid()) || keys.Distinct().Count() != keys.Count || keys.Any(inheritedKeys.Contains))
        {
            return TaxonomyErrors.InvalidAttributes;
        }

        OwnAttributes = [.. attributes.Select(a => a with { Label = a.Label.Trim(), Options = [.. a.Options.Select(o => o.Trim())] })];
        return Result.Success();
    }

    public Result MoveTo(Category? parent, int position, int subtreeHeight)
    {
        if (parent is not null && (parent.Vertical != Vertical || parent.Path == Path || parent.Path.StartsWith(Path + "/", StringComparison.Ordinal)))
        {
            return TaxonomyErrors.ParentMismatch;
        }

        if ((parent?.Depth ?? 0) + subtreeHeight > MaxDepth)
        {
            return TaxonomyErrors.TooDeep;
        }

        ParentId = parent?.Id;
        Depth = (parent?.Depth ?? 0) + 1;
        Path = parent is null ? Id.ToString() : $"{parent.Path}/{Id}";
        Position = position;
        return Result.Success();
    }

    /// <summary>Caminho e nível depois de a mãe mudar de lugar.</summary>
    public void Rebase(Category parent)
    {
        Path = $"{parent.Path}/{Id}";
        Depth = parent.Depth + 1;
    }

    public void Reposition(int position) => Position = position;

    /// <summary>RN-TAX-05: categoria com itens só é ocultada.</summary>
    public void Hide() => Hidden = true;

    public void Show() => Hidden = false;
}

/// <summary>Histórico imutável das regras e atributos (RN-TAX-04, CA-TAX-03).</summary>
public sealed class CategoryRuleChange : Entity<Guid>
{
    private CategoryRuleChange()
    {
    }

    private CategoryRuleChange(Guid id)
        : base(id)
    {
    }

    public Guid CategoryId { get; private set; }

    public Guid? ChangedBy { get; private set; }

    public DateTimeOffset ChangedAt { get; private set; }

    public string Kind { get; private set; } = string.Empty;

    public string? Before { get; private set; }

    public string? After { get; private set; }

    public static CategoryRuleChange Create(Guid categoryId, Guid? changedBy, DateTimeOffset at, string kind, string? before, string? after) =>
        new(Ids.New()) { CategoryId = categoryId, ChangedBy = changedBy, ChangedAt = at, Kind = kind, Before = before, After = after };
}
