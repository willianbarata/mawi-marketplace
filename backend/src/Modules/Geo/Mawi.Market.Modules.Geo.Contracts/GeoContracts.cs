using Mawi.Market.SharedKernel.Events;

namespace Mawi.Market.Modules.Geo.Contracts;

public static class GeoModuleInfo
{
    public const string Code = "geo";
    public const string Schema = "geo";
}

public static class GeoPermissions
{
    /// <summary>Gestor de cidade: cria, abre e pausa cidades e importa bairros (backoffice).</summary>
    public const string Manage = "geo.manage";
}

/// <summary>Situação da cidade (RN-GEO-03).</summary>
public static class CityStatuses
{
    public const string PreLaunch = "pre_launch";
    public const string Open = "open";
    public const string Paused = "paused";
}

public sealed record CityRef(Guid Id, string Name, string State, string Status)
{
    /// <summary>Só cidade aberta aparece para consumidores (RN-GEO-03, RN-SEL-08).</summary>
    public bool IsOpen => Status == CityStatuses.Open;
}

/// <summary>Consultas de cidade para outros módulos (implementada pelo módulo geo).</summary>
public interface ICityDirectory
{
    /// <summary>Cidade cadastrada pelo nome e UF (sem diferenciar acento e maiúscula), ou nulo.</summary>
    Task<CityRef?> FindByNameAsync(string name, string state, CancellationToken cancellationToken);

    /// <summary>Cidade cujo limite contém o ponto, ou nulo.</summary>
    Task<CityRef?> ResolveAsync(double latitude, double longitude, CancellationToken cancellationToken);
}

/// <summary>Frete de uma loja até um ponto (RN-GEO-01, RN-GEO-05): a faixa mais barata que contém o ponto.</summary>
public sealed record DeliveryQuote(bool Delivers, long? FeeCents, int? EtaMinutes, int DistanceMeters);

/// <summary>Usada pelo pedido (F2) para recusar endereço fora da área e cobrar a taxa certa.</summary>
public interface IDeliveryQuotes
{
    Task<DeliveryQuote> QuoteAsync(Guid sellerId, double latitude, double longitude, CancellationToken cancellationToken);
}

/// <summary>Endereço salvo do consumidor (cópia vai para o pedido, SPEC-ORD-001).</summary>
public sealed record CustomerAddressRef(Guid Id, string Text, string? Reference, string City, string State, double Latitude, double Longitude);

public interface ICustomerAddresses
{
    /// <summary>Endereço da própria conta, ou nulo (outra conta nunca vê).</summary>
    Task<CustomerAddressRef?> GetAsync(Guid accountId, Guid addressId, CancellationToken cancellationToken);
}

public sealed record CityOpenedIntegrationEvent(Guid CityId, string Name, string State) : IntegrationEvent;

public sealed record CityPausedIntegrationEvent(Guid CityId) : IntegrationEvent;

/// <summary>Origem geográfica e indicador de área de entrega da loja para busca por distância (SPEC-SRC-001).</summary>
public sealed record SellerGeoOrigin(Guid SellerId, double Latitude, double Longitude, bool HasDeliveryZone);

public interface IGeoSearchSource
{
    Task<SellerGeoOrigin?> GetSellerOriginAsync(Guid sellerId, CancellationToken cancellationToken);

    Task<IReadOnlyDictionary<Guid, SellerGeoOrigin>> ListSellerOriginsAsync(CancellationToken cancellationToken);
}
