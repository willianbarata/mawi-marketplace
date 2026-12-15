namespace Mawi.Market.SharedKernel.Domain;

/// <summary>
/// Recurso de um vendedor (loja ou vendedor pessoa física). O <c>ModuleDbContext</c> filtra as consultas pelo
/// vendedor do contexto e recusa gravar recurso de outro vendedor (docs/10-arquitetura.md §1 A3).
/// Leituras públicas (busca, vitrine) usam <c>IgnoreQueryFilters()</c> de forma explícita, em consultas revisadas.
/// </summary>
public interface IOwnedBySeller
{
    Guid SellerId { get; }
}
