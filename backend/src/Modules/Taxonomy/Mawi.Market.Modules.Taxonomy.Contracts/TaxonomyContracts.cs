using Mawi.Market.SharedKernel.Events;

namespace Mawi.Market.Modules.Taxonomy.Contracts;

public static class TaxonomyModuleInfo
{
    public const string Code = "taxonomy";
    public const string Schema = "taxonomy";
}

public static class TaxonomyPermissions
{
    /// <summary>Criar e editar categorias, regras e atributos (backoffice).</summary>
    public const string Manage = "taxonomy.manage";
}

/// <summary>Atributo que o item da categoria preenche.</summary>
public sealed record CategoryAttributeRef(string Key, string Label, string Type, IReadOnlyList<string> Options, bool Required);

/// <summary>Regras que valem na categoria (já com as herdadas).</summary>
public sealed record CategoryRulesRef(IReadOnlyList<string> RequiredLicenses, int? MinimumAge, bool Prohibited, TimeOnly? SaleFrom, TimeOnly? SaleTo);

public sealed record CategoryRef(Guid Id, string Vertical, string Name, string Slug, bool Hidden, CategoryRulesRef Rules, IReadOnlyList<CategoryAttributeRef> Attributes, Guid? ParentId = null, Guid? RootId = null);

/// <summary>Consulta de categorias para outros módulos (implementada pelo módulo taxonomy).</summary>
public interface ICategoryDirectory
{
    /// <summary>Categoria com regras e atributos efetivos (herdados + próprios); nulo se não existe.</summary>
    Task<CategoryRef?> GetAsync(Guid categoryId, CancellationToken cancellationToken);

    /// <summary>Todas as categorias da vertical com regras e atributos efetivos (importação e validação de catálogo).</summary>
    Task<IReadOnlyList<CategoryRef>> ListByVerticalAsync(string vertical, CancellationToken cancellationToken);
}

/// <summary>
/// Quem usa categorias (ex.: catalog) diz se há itens nela — para "excluir" virar "ocultar" (RN-TAX-05).
/// Implementada pelos módulos consumidores; sem nenhuma, a categoria é considerada sem uso.
/// </summary>
public interface ICategoryUsage
{
    Task<bool> IsInUseAsync(IReadOnlyCollection<Guid> categoryIds, CancellationToken cancellationToken);
}

/// <summary>Regras de categorias mudaram (RN-TAX-04): consumidores reavaliam os itens dessas categorias.</summary>
public sealed record CategoryRulesChangedIntegrationEvent(IReadOnlyList<Guid> CategoryIds) : IntegrationEvent;
