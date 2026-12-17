using Mawi.Market.Modules.Ads.Infrastructure;
using Mawi.Market.Modules.Audit.Infrastructure;
using Mawi.Market.Modules.Finance.Infrastructure;
using Mawi.Market.Modules.Geo.Infrastructure;
using Mawi.Market.Modules.Catalog.Infrastructure;
using Mawi.Market.Modules.Chat.Infrastructure;
using Mawi.Market.Modules.Couriers.Infrastructure;
using Mawi.Market.Modules.Delivery.Infrastructure;
using Mawi.Market.Modules.Identity.Infrastructure;
using Mawi.Market.Modules.Listings.Infrastructure;
using Mawi.Market.Modules.Notifications.Infrastructure;
using Mawi.Market.Modules.Ordering.Infrastructure;
using Mawi.Market.Modules.Partners.Infrastructure;
using Mawi.Market.Modules.Payments.Infrastructure;
using Mawi.Market.Modules.Reviews.Infrastructure;
using Mawi.Market.Modules.Taxonomy.Infrastructure;
using Mawi.Market.Modules.Sellers.Infrastructure;
using Mawi.Market.Modules.Search.Infrastructure;
using Mawi.Market.Modules.Support.Infrastructure;
using Mawi.Market.Modules.Template.Infrastructure;
using Mawi.Market.Modules.Trust.Infrastructure;
using Mawi.Market.Web.Modules;

namespace Mawi.Market.Api;

/// <summary>Todos os módulos do monólito. Módulo novo entra aqui (e na referência do .csproj).</summary>
public static class ModuleCatalog
{
    public static IReadOnlyList<IModule> All { get; } =
    [
        new AuditModule(),
        new GeoModule(),
        new IdentityModule(),
        new TaxonomyModule(),
        new SellersModule(),
        new CatalogModule(),
        new OrderingModule(),
        new PaymentsModule(),
        new DeliveryModule(),
        new NotificationsModule(),
        new ReviewsModule(),
        new FinanceModule(),
        new SupportModule(),
        new SearchModule(),
        new PartnersModule(),
        new ListingsModule(),
        new TrustModule(),
        new ChatModule(),
        new AdsModule(),
        new CouriersModule(),
        new TemplateModule(),
    ];
}
