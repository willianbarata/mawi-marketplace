using Mawi.Market.Modules.Search.Domain;
using Mawi.Market.Modules.Search.Infrastructure;
using Shouldly;

namespace Mawi.Market.Modules.Search.UnitTests;

public sealed class SearchModelTests
{
    [Fact]
    public void Criteria_rejeita_coordenadas_incompletas_ou_sort_por_distancia_sem_lat_lng()
    {
        ProductSearchCriteria.Create("ventilador", null, null, null, null, false, null, -22.32, null, 5, null, 1, 20)
            .IsFailure.ShouldBeTrue();
        ProductSearchCriteria.Create("ventilador", null, null, null, null, false, null, null, null, 5, null, 1, 20)
            .IsFailure.ShouldBeTrue();
        ProductSearchCriteria.Create("ventilador", null, null, null, null, false, null, null, null, null, ProductSortModes.Distance, 1, 20)
            .IsFailure.ShouldBeTrue();
        ProductSearchCriteria.Create("ventilador", null, null, 5000, 1000, false, null, null, null, null, null, 1, 20)
            .IsFailure.ShouldBeTrue();
    }

    [Fact]
    public void GeoDistance_calcula_distancia_arredondada_em_km()
    {
        // Rua das Flores (-22.3210, -49.0720) -> Rua dos Ipês (-22.3050, -49.0600) ≈ 2.2 km
        var km = GeoDistance.BetweenKm(-22.3210, -49.0720, -22.3050, -49.0600);
        km.ShouldNotBeNull();
        km.Value.ShouldBeInRange(1.9, 2.5);
        GeoDistance.BetweenKm(null, -49.07, -22.30, -49.06).ShouldBeNull();
    }

    [Fact]
    public void TypesenseQueryBuilder_monta_filtros_escapados_e_geopoint()
    {
        var criteria = ProductSearchCriteria.Create(
            "ventilador",
            "Eletroportáteis",
            "Brisa Casa",
            5000,
            20000,
            inStockOnly: true,
            deliversToday: true,
            latitude: -22.321,
            longitude: -49.072,
            radiusKm: 5,
            sort: ProductSortModes.Distance,
            page: 1,
            pageSize: 20).Value;

        var filter = TypesenseQueryBuilder.ProductFilter(criteria);
        filter.ShouldNotBeNull();
        filter.ShouldContain("category_name:=`Eletroportáteis`");
        filter.ShouldContain("brand:=`Brisa Casa`");
        filter.ShouldContain("price_cents:>=5000");
        filter.ShouldContain("price_cents:<=20000");
        filter.ShouldContain("in_stock:=true");
        filter.ShouldContain("delivers_today:=true");
        filter.ShouldContain("location:(-22.321, -49.072, 5 km)");

        TypesenseQueryBuilder.ProductSort(criteria).ShouldBe("location(-22.321, -49.072):asc");
    }

    [Fact]
    public void Query_vazia_normaliza_para_asterisco()
    {
        ProductSearchCriteria.NormalizeQuery(null).ShouldBe("*");
        ProductSearchCriteria.NormalizeQuery("   ").ShouldBe("*");
        ProductSearchCriteria.NormalizeQuery("  panela  ").ShouldBe("panela");
    }
}
