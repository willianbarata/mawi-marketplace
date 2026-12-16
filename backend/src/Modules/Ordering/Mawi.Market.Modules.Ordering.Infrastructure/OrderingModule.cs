using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Mawi.Market.Application;
using Mawi.Market.Application.Abstractions;
using Mawi.Market.Application.Messaging;
using Mawi.Market.Infrastructure.Outbox;
using Mawi.Market.Infrastructure.Persistence;
using Mawi.Market.Modules.Ordering.Application;
using Mawi.Market.Modules.Ordering.Contracts;
using Mawi.Market.Modules.Ordering.Infrastructure.Persistence;
using Mawi.Market.Web.Http;
using Mawi.Market.Web.Idempotency;
using Mawi.Market.Web.Modules;
using Mawi.Market.Web.Sellers;

namespace Mawi.Market.Modules.Ordering.Infrastructure;

/// <summary>Carrinho, checkout e pedido de delivery (SPEC-ORD-001).</summary>
public sealed class OrderingModule : IModule, IModuleMigrator
{
    public string Code => OrderingModuleInfo.Code;

    public bool IsCore => true;

    public void Register(IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleDbContext<OrderingDbContext>(
            OrderingModuleInfo.Schema,
            sp => sp.GetRequiredService<IOptions<DatabaseOptions>>().Value.ConnectionString);
        services.AddScoped<IOrderingStore, OrderingStore>();
        services.AddSingleton(configuration.GetSection(OrderingOptions.Section).Get<OrderingOptions>() ?? new OrderingOptions());
        services.AddScoped<CartView>();
        services.AddScoped<MarketCartView>();
        services.AddScoped<Checkout>();
        services.AddScoped<Money>();
        services.AddScoped<IOrderPayments, OrderPayments>();
        services.AddScoped<IOrderDeliveries, OrderDeliveries>();
        services.AddScoped<IOrderReviews, OrderReviews>();
        services.AddScoped<IOrderSupport, OrderSupport>();
        services.AddScoped<IOrderingPartnerGateway, OrderingPartnerGateway>();
        services.AddHandlersFromAssembly(typeof(IOrderingStore).Assembly);
        if (configuration.GetValue("Outbox:Enabled", true))
        {
            services.AddSingleton<IHostedService, OutboxProcessor<OrderingDbContext>>();
            services.AddSingleton<IHostedService, OrderTimeoutsJob>();
        }
    }

    public void MapEndpoints(IEndpointRouteBuilder api)
    {
        var me = api.MapGroup("/me").WithTags("MyOrders").RequireAuthorization();

        me.MapGet("/cart", async (IDispatcher d, CancellationToken ct) => (await d.Send(new GetCartQuery(), ct)).ToHttp())
            .Produces<CartDto>()
            .WithName("GetCart");

        me.MapPut("/cart/lines", async (PutCartLineCommand body, IDispatcher d, CancellationToken ct) => (await d.Send(body, ct)).ToHttp())
            .Produces<CartDto>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("PutCartLine");

        me.MapDelete("/cart/lines/{lineId:guid}", async (Guid lineId, IDispatcher d, CancellationToken ct) => (await d.Send(new RemoveCartLineCommand(lineId), ct)).ToHttp())
            .Produces<CartDto>()
            .WithName("RemoveCartLine");

        me.MapDelete("/cart", async (IDispatcher d, CancellationToken ct) => (await d.Send(new ClearCartCommand(), ct)).ToHttp())
            .Produces(StatusCodes.Status204NoContent)
            .WithName("ClearCart");

        me.MapPost("/checkout/quote", async (QuoteCheckoutQuery body, IDispatcher d, CancellationToken ct) => (await d.Send(body, ct)).ToHttp())
            .Produces<CheckoutQuoteDto>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("QuoteCheckout");

        me.MapPost("/orders", async (PlaceOrderCommand body, IDispatcher d, CancellationToken ct) =>
                (await d.Send(body, ct)).ToCreated(o => $"/api/v1/me/orders/{o.Id}"))
            .WithIdempotency()
            .Produces<PlacedOrderDto>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("PlaceOrder");

        me.MapGet("/orders", async (IDispatcher d, CancellationToken ct) => (await d.Send(new ListMyOrdersQuery(), ct)).ToHttp())
            .Produces<IReadOnlyList<OrderDto>>()
            .WithName("ListMyOrders");

        me.MapGet("/orders/{id:guid}", async (Guid id, IDispatcher d, CancellationToken ct) => (await d.Send(new GetMyOrderQuery(id), ct)).ToHttp())
            .Produces<OrderDto>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithName("GetMyOrder");

        me.MapPost("/orders/{id:guid}/cancel", async (Guid id, ReasonBody? body, IDispatcher d, CancellationToken ct) => (await d.Send(new CancelMyOrderCommand(id, body?.Reason), ct)).ToHttp())
            .Produces<OrderDto>()
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("CancelMyOrder");

        me.MapPost("/orders/{id:guid}/substitution", async (Guid id, AnswerBody body, IDispatcher d, CancellationToken ct) => (await d.Send(new AnswerSubstitutionCommand(id, body.Accept), ct)).ToHttp())
            .Produces<OrderDto>()
            .WithName("AnswerSubstitution");

        me.MapPost("/orders/{id:guid}/reorder", async (Guid id, IDispatcher d, CancellationToken ct) => (await d.Send(new ReorderCommand(id), ct)).ToHttp())
            .Produces<CartDto>()
            .WithName("Reorder");

        me.MapGet("/repurchase", async (IDispatcher d, CancellationToken ct) => (await d.Send(new GetRepurchaseQuery(), ct)).ToHttp())
            .Produces<IReadOnlyList<RepurchaseDto>>()
            .WithName("GetRepurchaseSuggestions");

        // Carrinho multi-loja e pedido-pai (SPEC-MKT-001).
        me.MapGet("/market/cart", async (IDispatcher d, CancellationToken ct) => (await d.Send(new GetMarketCartQuery(), ct)).ToHttp())
            .Produces<MarketCartDto>()
            .WithName("GetMarketCart");

        me.MapPut("/market/cart/lines", async (PutMarketCartLineCommand body, IDispatcher d, CancellationToken ct) => (await d.Send(body, ct)).ToHttp())
            .Produces<MarketCartDto>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("PutMarketCartLine");

        me.MapDelete("/market/cart/lines/{lineId:guid}", async (Guid lineId, IDispatcher d, CancellationToken ct) => (await d.Send(new RemoveMarketCartLineCommand(lineId), ct)).ToHttp())
            .Produces<MarketCartDto>()
            .WithName("RemoveMarketCartLine");

        me.MapPut("/market/cart/stores/{sellerId:guid}/fulfillment", async (Guid sellerId, FulfillmentBody body, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new SetMarketCartFulfillmentCommand(sellerId, body.FulfillmentMode), ct)).ToHttp())
            .Produces<MarketCartDto>()
            .ProducesValidationProblem()
            .WithName("SetMarketCartFulfillment");

        me.MapDelete("/market/cart", async (IDispatcher d, CancellationToken ct) => (await d.Send(new ClearMarketCartCommand(), ct)).ToHttp())
            .Produces(StatusCodes.Status204NoContent)
            .WithName("ClearMarketCart");

        me.MapPost("/market/checkout/quote", async (QuoteMarketCheckoutQuery body, IDispatcher d, CancellationToken ct) => (await d.Send(body, ct)).ToHttp())
            .Produces<MarketCheckoutQuoteDto>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("QuoteMarketCheckout");

        me.MapPost("/checkouts", async (PlaceMarketCheckoutCommand body, IDispatcher d, CancellationToken ct) =>
                (await d.Send(body, ct)).ToCreated(c => $"/api/v1/me/checkouts/{c.CheckoutId}"))
            .WithIdempotency()
            .Produces<PlacedCheckoutDto>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("PlaceMarketCheckout");

        me.MapGet("/checkouts", async (IDispatcher d, CancellationToken ct) => (await d.Send(new ListMyCheckoutsQuery(), ct)).ToHttp())
            .Produces<IReadOnlyList<CheckoutDetailDto>>()
            .WithName("ListMyCheckouts");

        me.MapGet("/checkouts/{id:guid}", async (Guid id, IDispatcher d, CancellationToken ct) => (await d.Send(new GetMyCheckoutQuery(id), ct)).ToHttp())
            .Produces<CheckoutDetailDto>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithName("GetMyCheckout");

        // Devolução e direito de arrependimento (SPEC-MKT-002).
        me.MapPost("/orders/{orderId:guid}/return", async (Guid orderId, RequestReturnBody body, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new RequestReturnCommand(orderId, body.Reason, body.LogisticsMode, body.Description, body.Items), ct))
                    .ToCreated(r => $"/api/v1/me/orders/{r.OrderId}/return"))
            .WithIdempotency()
            .Produces<ReturnDto>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("RequestReturn");

        me.MapGet("/orders/{orderId:guid}/return", async (Guid orderId, IDispatcher d, CancellationToken ct) => (await d.Send(new GetMyOrderReturnQuery(orderId), ct)).ToHttp())
            .Produces<ReturnDto>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithName("GetMyOrderReturn");

        me.MapGet("/returns", async (IDispatcher d, CancellationToken ct) => (await d.Send(new ListMyReturnsQuery(), ct)).ToHttp())
            .Produces<IReadOnlyList<ReturnDto>>()
            .WithName("ListMyReturns");

        me.MapPost("/returns/{id:guid}/photos", async (Guid id, IFormFile file, IDispatcher d, CancellationToken ct) =>
            {
                var bytes = await Files.ReadAsync(file, FileKinds.MaxImageBytes, ct);
                return bytes.IsFailure ? ResultExtensions.Problem(bytes.Error) : (await d.Send(new UploadReturnPhotoCommand(id, bytes.Value), ct)).ToHttp();
            })
            .DisableAntiforgery()
            .Accepts<IFormFile>("multipart/form-data")
            .Produces<ReturnDto>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("UploadReturnPhoto");

        me.MapPost("/returns/{id:guid}/mark-returned", async (Guid id, IDispatcher d, CancellationToken ct) => (await d.Send(new MarkReturnSentCommand(id), ct)).ToHttp())
            .Produces<ReturnDto>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("MarkReturnSent");

        api.MapGet("/returns/{id:guid}/photos/{photoId:guid}", async (Guid id, Guid photoId, bool? thumb, IDispatcher d, IFileStorage files, HttpContext http, CancellationToken ct) =>
            {
                var key = await d.Send(new GetReturnPhotoQuery(id, photoId, thumb ?? false), ct);
                return key.IsFailure ? ResultExtensions.Problem(key.Error) : await Files.ServeAsync(files, key.Value, ct, context: http);
            })
            .WithTags("MyOrders")
            .RequireAuthorization()
            .Produces(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithName("GetReturnPhoto");

        var store = api.MapGroup("/seller").WithTags("StoreOrders").RequireSeller();

        store.MapGet("/orders", async (string? scope, IDispatcher d, CancellationToken ct) => (await d.Send(new ListSellerOrdersQuery(scope), ct)).ToHttp())
            .Produces<IReadOnlyList<SellerOrderDto>>()
            .WithName("ListSellerOrders");

        store.MapGet("/orders/{id:guid}", async (Guid id, IDispatcher d, CancellationToken ct) => (await d.Send(new GetSellerOrderQuery(id), ct)).ToHttp())
            .Produces<SellerOrderDto>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithName("GetSellerOrder");

        store.MapPost("/orders/{id:guid}/accept", async (Guid id, AcceptBody? body, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new SellerOrderCommand(id, SellerOrderAction.Accept, PrepMinutes: body?.PrepMinutes), ct)).ToHttp())
            .Produces<SellerOrderDto>()
            .WithName("AcceptOrder");

        store.MapPost("/orders/{id:guid}/reject", async (Guid id, ReasonBody body, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new SellerOrderCommand(id, SellerOrderAction.Reject, Reason: body.Reason), ct)).ToHttp())
            .Produces<SellerOrderDto>()
            .WithName("RejectOrder");

        store.MapPost("/orders/{id:guid}/preparing", async (Guid id, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new SellerOrderCommand(id, SellerOrderAction.Preparing), ct)).ToHttp())
            .Produces<SellerOrderDto>()
            .WithName("MarkOrderPreparing");

        store.MapPost("/orders/{id:guid}/ready", async (Guid id, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new SellerOrderCommand(id, SellerOrderAction.Ready), ct)).ToHttp())
            .Produces<SellerOrderDto>()
            .WithName("MarkOrderReady");

        store.MapPost("/orders/{id:guid}/cancel", async (Guid id, ReasonBody body, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new SellerOrderCommand(id, SellerOrderAction.Cancel, Reason: body.Reason), ct)).ToHttp())
            .Produces<SellerOrderDto>()
            .WithName("CancelOrderByStore");

        store.MapPost("/orders/{id:guid}/lines/{lineId:guid}/remove", async (Guid id, Guid lineId, ReasonBody body, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new SellerOrderCommand(id, SellerOrderAction.RemoveLine, Reason: body.Reason, LineId: lineId), ct)).ToHttp())
            .Produces<SellerOrderDto>()
            .WithName("RemoveOrderLine");

        store.MapPost("/orders/{id:guid}/lines/{lineId:guid}/substitution", async (Guid id, Guid lineId, SubstitutionBody body, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new SellerOrderCommand(id, SellerOrderAction.ProposeSubstitution, LineId: lineId, ReplacementItemId: body.ItemId, ReplacementSizeId: body.SizeId), ct)).ToHttp())
            .Produces<SellerOrderDto>()
            .WithName("ProposeSubstitution");

        store.MapGet("/order-settings", async (IDispatcher d, CancellationToken ct) => (await d.Send(new GetOrderSettingsQuery(), ct)).ToHttp())
            .Produces<OrderSettingsDto>()
            .WithName("GetOrderSettings");

        store.MapPut("/order-settings", async (UpdateOrderSettingsCommand body, IDispatcher d, CancellationToken ct) => (await d.Send(body, ct)).ToHttp())
            .Produces(StatusCodes.Status204NoContent)
            .ProducesValidationProblem()
            .WithName("UpdateOrderSettings");

        store.MapGet("/orders/metrics", async (int? days, IDispatcher d, CancellationToken ct) => (await d.Send(new GetSellerOrderMetricsQuery(days ?? 30), ct)).ToHttp())
            .Produces<SellerOrderMetricsDto>()
            .WithName("GetSellerOrderMetrics");

        store.MapPost("/orders/{id:guid}/pickup-confirm", async (Guid id, PickupConfirmBody body, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new ConfirmPickupCommand(id, body.Code), ct)).ToHttp())
            .Produces<SellerOrderDto>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("ConfirmOrderPickup");

        store.MapGet("/returns", async (string? status, IDispatcher d, CancellationToken ct) => (await d.Send(new ListSellerReturnsQuery(status), ct)).ToHttp())
            .Produces<IReadOnlyList<ReturnDto>>()
            .WithName("ListSellerReturns");

        store.MapGet("/returns/{id:guid}", async (Guid id, IDispatcher d, CancellationToken ct) => (await d.Send(new GetSellerReturnQuery(id), ct)).ToHttp())
            .Produces<ReturnDto>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithName("GetSellerReturn");

        store.MapPost("/returns/{id:guid}/approve", async (Guid id, ApproveReturnBody? body, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new ApproveReturnCommand(id, body?.LogisticsMode, body?.Instructions), ct)).ToHttp())
            .Produces<ReturnDto>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("ApproveReturn");

        store.MapPost("/returns/{id:guid}/reject", async (Guid id, ReasonBody body, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new RejectReturnCommand(id, body.Reason ?? string.Empty), ct)).ToHttp())
            .Produces<ReturnDto>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("RejectReturn");

        store.MapPut("/returns/{id:guid}/logistics", async (Guid id, UpdateLogisticsBody body, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new UpdateReturnLogisticsCommand(id, body.LogisticsMode, body.Instructions), ct)).ToHttp())
            .Produces<ReturnDto>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("UpdateReturnLogistics");

        store.MapPost("/returns/{id:guid}/confirm-receipt", async (Guid id, ConfirmReceiptBody? body, IDispatcher d, CancellationToken ct) =>
                (await d.Send(new ConfirmReturnReceiptCommand(id, body?.Restock ?? false), ct)).ToHttp())
            .WithIdempotency()
            .Produces<ReturnDto>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("ConfirmReturnReceipt");
    }

    public async Task MigrateAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        var db = services.GetRequiredService<OrderingDbContext>();
        await db.Database.MigrateAsync(cancellationToken);
    }
}

public sealed record ReasonBody(string? Reason);

public sealed record AnswerBody(bool Accept);

public sealed record AcceptBody(int? PrepMinutes);

public sealed record SubstitutionBody(Guid ItemId, Guid? SizeId);

public sealed record FulfillmentBody(string FulfillmentMode);

public sealed record PickupConfirmBody(string Code);

public sealed record RequestReturnBody(string Reason, string? LogisticsMode = null, string? Description = null, IReadOnlyList<RequestReturnItemInput>? Items = null);

public sealed record ApproveReturnBody(string? LogisticsMode = null, string? Instructions = null);

public sealed record UpdateLogisticsBody(string LogisticsMode, string? Instructions = null);

public sealed record ConfirmReceiptBody(bool Restock = false);

/// <summary>Prazos do pedido a cada 30 s (CA-ORD-03, RN-DLV-06, RN-PAY-05).</summary>
internal sealed class OrderTimeoutsJob(IServiceScopeFactory scopes, ILogger<OrderTimeoutsJob> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(30));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var result = await scope.ServiceProvider.GetRequiredService<IDispatcher>().Send(new ProcessOrderTimeoutsCommand(), stoppingToken);
                if (result.IsSuccess && result.Value is { } r && r.Expired + r.SubstitutionsResolved + r.UnpaidCancelled > 0)
                {
                    logger.LogInformation("Prazos de pedido: {Expired} expirados, {Substitutions} trocas sem resposta, {Unpaid} sem pagamento", r.Expired, r.SubstitutionsResolved, r.UnpaidCancelled);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Falha na rotina de prazos de pedido");
            }
        }
    }
}
