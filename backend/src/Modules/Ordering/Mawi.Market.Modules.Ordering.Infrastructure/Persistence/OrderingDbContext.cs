using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.Extensions.DependencyInjection;
using Mawi.Market.Infrastructure;
using Mawi.Market.Infrastructure.Persistence;
using Mawi.Market.Modules.Ordering.Application;
using Mawi.Market.Modules.Ordering.Contracts;
using Mawi.Market.Modules.Ordering.Domain;
using MarketCheckout = Mawi.Market.Modules.Ordering.Domain.Checkout;

namespace Mawi.Market.Modules.Ordering.Infrastructure.Persistence;

/// <summary>Schema "ordering" (SPEC-ORD-001 §6.4). Pedido com seller_id (filtro de dono) e customer_id.</summary>
public sealed class OrderingDbContext(DbContextOptions<OrderingDbContext> options, IServiceProvider services)
    : ModuleDbContext(options, services)
{
    public override string Schema => OrderingModuleInfo.Schema;

    public DbSet<Cart> Carts => Set<Cart>();

    public DbSet<MarketCart> MarketCarts => Set<MarketCart>();

    public DbSet<MarketCheckout> Checkouts => Set<MarketCheckout>();

    public DbSet<Order> Orders => Set<Order>();

    public DbSet<StoreOrderSettings> Settings => Set<StoreOrderSettings>();

    public DbSet<OrderCounter> Counters => Set<OrderCounter>();

    public DbSet<ReturnRequest> ReturnRequests => Set<ReturnRequest>();
}

/// <summary>Último número de pedido do dia por loja: incrementado num único comando atômico (pedidos simultâneos não repetem número).</summary>
public sealed class OrderCounter
{
    public Guid SellerId { get; set; }

    public DateOnly LocalDate { get; set; }

    public int LastNumber { get; set; }
}

internal sealed class OrderCounterConfiguration : IEntityTypeConfiguration<OrderCounter>
{
    public void Configure(EntityTypeBuilder<OrderCounter> builder)
    {
        builder.ToTable("order_counters");
        builder.HasKey(x => new { x.SellerId, x.LocalDate });
    }
}

internal static class Json<T>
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

internal sealed class CartConfiguration : IEntityTypeConfiguration<Cart>
{
    public void Configure(EntityTypeBuilder<Cart> builder)
    {
        builder.ToTable("carts");
        builder.HasKey(x => x.Id);
        Json<List<CartLine>>.Map(builder.Property(x => x.Lines));
    }
}

internal sealed class MarketCartConfiguration : IEntityTypeConfiguration<MarketCart>
{
    public void Configure(EntityTypeBuilder<MarketCart> builder)
    {
        builder.ToTable("market_carts");
        builder.HasKey(x => x.Id);
        Json<List<MarketCartLine>>.Map(builder.Property(x => x.Lines));
        Json<Dictionary<Guid, FulfillmentMode>>.Map(builder.Property(x => x.Fulfillments));
    }
}

internal sealed class CheckoutConfiguration : IEntityTypeConfiguration<MarketCheckout>
{
    public void Configure(EntityTypeBuilder<MarketCheckout> builder)
    {
        builder.ToTable("checkouts");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.PaymentMethod).HasConversion<string>().HasMaxLength(30);
        Json<List<Guid>>.Map(builder.Property(x => x.OrderIds));
        builder.HasIndex(x => new { x.CustomerId, x.CreatedAt });
    }
}

internal sealed class OrderConfiguration : IEntityTypeConfiguration<Order>
{
    public void Configure(EntityTypeBuilder<Order> builder)
    {
        builder.ToTable("orders");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.SellerName).HasMaxLength(120);
        builder.Property(x => x.CustomerName).HasMaxLength(120);
        builder.Property(x => x.CustomerPhone).HasMaxLength(13);
        builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(30);
        builder.Property(x => x.PaymentMethod).HasConversion<string>().HasMaxLength(30);
        builder.Property(x => x.FulfillmentMode).HasConversion<string>().HasMaxLength(20).HasDefaultValue(FulfillmentMode.Delivery);
        builder.Property(x => x.Notes).HasMaxLength(300);
        builder.Property(x => x.DeliveryCode).HasMaxLength(4);
        builder.Property(x => x.CancelReason).HasMaxLength(Order.ReasonMaxLength);
        builder.Property(x => x.FiscalKey).HasMaxLength(44);
        Json<List<OrderLine>>.Map(builder.Property(x => x.Lines));
        Json<DeliveryAddress>.Map(builder.Property(x => x.Address));
        Json<List<OrderEvent>>.Map(builder.Property(x => x.History));
        builder.Property(x => x.PendingSubstitution)
            .HasConversion(v => v == null ? null : Json<Substitution>.Write(v), s => s == null ? null : Json<Substitution>.Read(s))
            .HasColumnType("jsonb");
        builder.Ignore(x => x.SubtotalCents);
        builder.Ignore(x => x.TotalCents);
        builder.Ignore(x => x.IsActive);
        builder.Ignore(x => x.IsPaidOnline);
        builder.HasIndex(x => new { x.SellerId, x.LocalDate, x.Number }).IsUnique();
        builder.HasIndex(x => new { x.SellerId, x.Status, x.PlacedAt });
        builder.HasIndex(x => new { x.CustomerId, x.PlacedAt });
        builder.HasIndex(x => x.CheckoutId);
        builder.HasIndex(x => new { x.Status, x.AcceptDeadline });
    }
}

internal sealed class StoreOrderSettingsConfiguration : IEntityTypeConfiguration<StoreOrderSettings>
{
    public void Configure(EntityTypeBuilder<StoreOrderSettings> builder)
    {
        builder.ToTable("store_settings");
        builder.HasKey(x => x.Id);
    }
}

internal sealed class ReturnRequestConfiguration : IEntityTypeConfiguration<ReturnRequest>
{
    public void Configure(EntityTypeBuilder<ReturnRequest> builder)
    {
        builder.ToTable("return_requests");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.SellerName).HasMaxLength(120);
        builder.Property(x => x.Reason).HasConversion<string>().HasMaxLength(20);
        builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
        builder.Property(x => x.LogisticsMode).HasConversion<string>().HasMaxLength(20);
        builder.Property(x => x.Description).HasMaxLength(ReturnRequest.MaxDescriptionLength);
        builder.Property(x => x.ReverseInstructions).HasMaxLength(ReturnRequest.MaxInstructionsLength);
        builder.Property(x => x.SellerDecisionReason).HasMaxLength(ReturnRequest.MaxDecisionReasonLength);
        Json<List<ReturnItem>>.Map(builder.Property(x => x.Items));
        Json<List<ReturnPhoto>>.Map(builder.Property(x => x.Photos));
        builder.HasIndex(x => x.OrderId).IsUnique();
        builder.HasIndex(x => new { x.SellerId, x.Status, x.RequestedAt });
        builder.HasIndex(x => new { x.CustomerId, x.RequestedAt });
        builder.HasIndex(x => new { x.Status, x.StoreReviewDeadline });
        builder.HasIndex(x => new { x.Status, x.StoreConfirmDeadline });
    }
}

internal sealed class OrderingStore(OrderingDbContext db) : IOrderingStore
{
    private static readonly OrderStatus[] Active =
        [OrderStatus.AwaitingPayment, OrderStatus.AwaitingAcceptance, OrderStatus.Accepted, OrderStatus.Preparing, OrderStatus.Ready, OrderStatus.OutForDelivery];

    public Task<Cart?> GetCartAsync(Guid customerId, CancellationToken cancellationToken) => db.Carts.SingleOrDefaultAsync(c => c.Id == customerId, cancellationToken);

    public Task<MarketCart?> GetMarketCartAsync(Guid customerId, CancellationToken cancellationToken) => db.MarketCarts.SingleOrDefaultAsync(c => c.Id == customerId, cancellationToken);

    public Task<MarketCheckout?> GetCheckoutAsync(Guid checkoutId, CancellationToken cancellationToken) => db.Checkouts.SingleOrDefaultAsync(c => c.Id == checkoutId, cancellationToken);

    public async Task<IReadOnlyList<MarketCheckout>> ListCustomerCheckoutsAsync(Guid customerId, int take, CancellationToken cancellationToken) =>
        await db.Checkouts.Where(c => c.CustomerId == customerId).OrderByDescending(c => c.CreatedAt).Take(take).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<Order>> ListOrdersByCheckoutAsync(Guid checkoutId, CancellationToken cancellationToken) =>
        await db.Orders.IgnoreQueryFilters().Where(o => o.CheckoutId == checkoutId).OrderBy(o => o.SellerName).ToListAsync(cancellationToken);

    public Task<Order?> GetCustomerOrderAsync(Guid orderId, Guid customerId, CancellationToken cancellationToken) =>
        db.Orders.IgnoreQueryFilters().SingleOrDefaultAsync(o => o.Id == orderId && o.CustomerId == customerId, cancellationToken);

    public Task<Order?> GetSellerOrderAsync(Guid orderId, CancellationToken cancellationToken) => db.Orders.SingleOrDefaultAsync(o => o.Id == orderId, cancellationToken);

    public Task<Order?> GetOrderOfAnyAsync(Guid orderId, CancellationToken cancellationToken) => db.Orders.IgnoreQueryFilters().SingleOrDefaultAsync(o => o.Id == orderId, cancellationToken);

    public async Task<IReadOnlyList<Order>> ListCustomerOrdersAsync(Guid customerId, int take, CancellationToken cancellationToken) =>
        await db.Orders.IgnoreQueryFilters().Where(o => o.CustomerId == customerId).OrderByDescending(o => o.PlacedAt).Take(take).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<Order>> ListSellerOrdersAsync(bool active, DateTimeOffset since, CancellationToken cancellationToken)
    {
        var query = active ? db.Orders.Where(o => Active.Contains(o.Status)) : db.Orders.Where(o => !Active.Contains(o.Status) && o.PlacedAt >= since);
        return await query.OrderByDescending(o => o.PlacedAt).Take(200).ToListAsync(cancellationToken);
    }

    /// <summary>
    /// Próximo número do dia numa só instrução (INSERT … ON CONFLICT … RETURNING): duas compras ao mesmo tempo não pegam o
    /// mesmo número (achado pelo teste de carga "sexta à noite"). O primeiro do dia parte do maior número já gravado.
    /// </summary>
    public async Task<int> NextNumberAsync(Guid sellerId, DateOnly localDate, CancellationToken cancellationToken) =>
        (await db.Database.SqlQuery<int>($"""
            INSERT INTO ordering.order_counters (seller_id, local_date, last_number)
            VALUES ({sellerId}, {localDate}, COALESCE((SELECT MAX(number) FROM ordering.orders WHERE seller_id = {sellerId} AND local_date = {localDate}), 0) + 1)
            ON CONFLICT (seller_id, local_date) DO UPDATE SET last_number = order_counters.last_number + 1
            RETURNING last_number AS "Value"
            """).ToListAsync(cancellationToken)).Single();

    public Task<int> CountExpiredAsync(Guid sellerId, DateOnly localDate, CancellationToken cancellationToken) =>
        db.Orders.IgnoreQueryFilters().CountAsync(o => o.SellerId == sellerId && o.LocalDate == localDate && o.Status == OrderStatus.Expired, cancellationToken);

    public async Task<IReadOnlyList<Order>> ListPastAcceptDeadlineAsync(DateTimeOffset now, CancellationToken cancellationToken) =>
        await db.Orders.IgnoreQueryFilters().Where(o => o.Status == OrderStatus.AwaitingAcceptance && o.AcceptDeadline <= now).Take(200).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<Order>> ListWithSubstitutionAsync(CancellationToken cancellationToken) =>
        await db.Orders.IgnoreQueryFilters().Where(o => (o.Status == OrderStatus.Accepted || o.Status == OrderStatus.Preparing) && o.PendingSubstitution != null).Take(200).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<Order>> ListUnpaidSinceAsync(DateTimeOffset before, CancellationToken cancellationToken) =>
        await db.Orders.IgnoreQueryFilters().Where(o => o.Status == OrderStatus.AwaitingPayment && o.PlacedAt <= before).Take(200).ToListAsync(cancellationToken);

    public Task<StoreOrderSettings?> GetSettingsOfAnyAsync(Guid sellerId, CancellationToken cancellationToken) =>
        db.Settings.IgnoreQueryFilters().SingleOrDefaultAsync(s => s.Id == sellerId, cancellationToken);

    public async Task<IReadOnlyList<Order>> ListSellerOrdersSinceAsync(DateTimeOffset since, CancellationToken cancellationToken) =>
        await db.Orders.Where(o => o.PlacedAt >= since).ToListAsync(cancellationToken);

    public Task<ReturnRequest?> GetReturnByOrderAsync(Guid orderId, CancellationToken cancellationToken) =>
        db.ReturnRequests.IgnoreQueryFilters().SingleOrDefaultAsync(r => r.OrderId == orderId, cancellationToken);

    public Task<ReturnRequest?> GetReturnOfAnyAsync(Guid returnId, CancellationToken cancellationToken) =>
        db.ReturnRequests.IgnoreQueryFilters().SingleOrDefaultAsync(r => r.Id == returnId, cancellationToken);

    public Task<ReturnRequest?> GetSellerReturnAsync(Guid returnId, CancellationToken cancellationToken) =>
        db.ReturnRequests.SingleOrDefaultAsync(r => r.Id == returnId, cancellationToken);

    public async Task<IReadOnlyList<ReturnRequest>> ListCustomerReturnsAsync(Guid customerId, int take, CancellationToken cancellationToken) =>
        await db.ReturnRequests.IgnoreQueryFilters().Where(r => r.CustomerId == customerId).OrderByDescending(r => r.RequestedAt).Take(take).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<ReturnRequest>> ListSellerReturnsAsync(ReturnStatus? status, int take, CancellationToken cancellationToken)
    {
        var query = status is { } s ? db.ReturnRequests.Where(r => r.Status == s) : db.ReturnRequests;
        return await query.OrderByDescending(r => r.RequestedAt).Take(take).ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<ReturnRequest>> ListReturnsPastReviewDeadlineAsync(DateTimeOffset now, CancellationToken cancellationToken) =>
        await db.ReturnRequests.IgnoreQueryFilters()
            .Where(r => r.Status == ReturnStatus.Requested && r.StoreReviewDeadline != null && r.StoreReviewDeadline <= now)
            .Take(200)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<ReturnRequest>> ListReturnsPastConfirmDeadlineAsync(DateTimeOffset now, CancellationToken cancellationToken) =>
        await db.ReturnRequests.IgnoreQueryFilters()
            .Where(r => (r.Status == ReturnStatus.Approved || r.Status == ReturnStatus.ItemReturned) && r.StoreConfirmDeadline != null && r.StoreConfirmDeadline <= now)
            .Take(200)
            .ToListAsync(cancellationToken);

    public void Add(Cart cart) => db.Carts.Add(cart);

    public void Add(MarketCart cart) => db.MarketCarts.Add(cart);

    public void Add(MarketCheckout checkout) => db.Checkouts.Add(checkout);

    public void Add(Order order) => db.Orders.Add(order);

    public void Add(StoreOrderSettings settings) => db.Settings.Add(settings);

    public void Add(ReturnRequest request) => db.ReturnRequests.Add(request);

    public Task SaveChangesAsync(CancellationToken cancellationToken) => db.SaveChangesAsync(cancellationToken);
}

internal sealed class OrderingDbContextDesignFactory : IDesignTimeDbContextFactory<OrderingDbContext>
{
    public OrderingDbContext CreateDbContext(string[] args)
    {
        var services = new ServiceCollection().AddMarketInfrastructure().BuildServiceProvider();
        var options = new DbContextOptionsBuilder<OrderingDbContext>()
            .UseNpgsql("Host=localhost;Database=mawi_market", o => o.MigrationsHistoryTable("__ef_migrations_history", OrderingModuleInfo.Schema).UseNetTopologySuite())
            .UseSnakeCaseNamingConvention()
            .Options;
        return new OrderingDbContext(options, services);
    }
}
