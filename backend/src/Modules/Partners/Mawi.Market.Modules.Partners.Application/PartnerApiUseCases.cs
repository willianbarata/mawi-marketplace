using Mawi.Market.Application.Messaging;
using Mawi.Market.Modules.Audit.Contracts;
using Mawi.Market.Modules.Catalog.Contracts;
using Mawi.Market.Modules.Finance.Contracts;
using Mawi.Market.Modules.Ordering.Contracts;
using Mawi.Market.Modules.Partners.Contracts;
using Mawi.Market.Modules.Partners.Domain;
using Mawi.Market.Modules.Sellers.Contracts;
using Mawi.Market.SharedKernel.Results;

namespace Mawi.Market.Modules.Partners.Application;

// ---------- API de Parceiros (/api/v1/partners/v1/*) ----------

public sealed record PartnerListProductsQuery : IQuery<IReadOnlyList<PartnerProductSnapshot>>;

internal sealed class PartnerListProductsHandler(IPartnerContext partner, ICatalogPartnerGateway catalog)
    : IQueryHandler<PartnerListProductsQuery, IReadOnlyList<PartnerProductSnapshot>>
{
    public async Task<Result<IReadOnlyList<PartnerProductSnapshot>>> Handle(PartnerListProductsQuery request, CancellationToken cancellationToken)
    {
        var p = partner.Require();
        if (!p.HasScope(PartnerScopeNames.CatalogRead) && !p.HasScope(PartnerScopeNames.CatalogWrite))
        {
            return PartnersErrors.ScopeRequired;
        }

        return Result.Success(await catalog.ListProductsAsync(p.SellerId, cancellationToken));
    }
}

public sealed record PartnerUpsertProductCommand(PartnerProductUpsertInput Input) : ICommand<PartnerProductSnapshot>;

internal sealed class PartnerUpsertProductHandler(IPartnerContext partner, ICatalogPartnerGateway catalog)
    : ICommandHandler<PartnerUpsertProductCommand, PartnerProductSnapshot>
{
    public async Task<Result<PartnerProductSnapshot>> Handle(PartnerUpsertProductCommand request, CancellationToken cancellationToken)
    {
        var p = partner.Require();
        if (!p.HasScope(PartnerScopeNames.CatalogWrite))
        {
            return PartnersErrors.ScopeRequired;
        }

        return await catalog.UpsertProductAsync(p.SellerId, request.Input, cancellationToken);
    }
}

public sealed record PartnerUpdateStockBatchCommand(IReadOnlyList<PartnerStockUpdateItem> Items) : ICommand<PartnerStockBatchResult>;

internal sealed class PartnerUpdateStockBatchHandler(IPartnerContext partner, ICatalogPartnerGateway catalog)
    : ICommandHandler<PartnerUpdateStockBatchCommand, PartnerStockBatchResult>
{
    public async Task<Result<PartnerStockBatchResult>> Handle(PartnerUpdateStockBatchCommand request, CancellationToken cancellationToken)
    {
        var p = partner.Require();
        if (!p.HasScope(PartnerScopeNames.StockWrite) && !p.HasScope(PartnerScopeNames.CatalogWrite))
        {
            return PartnersErrors.ScopeRequired;
        }

        return await catalog.UpdateStockBatchAsync(p.SellerId, request.Items, cancellationToken);
    }
}

public sealed record PartnerListOrdersQuery(bool ActiveOnly = true, int Days = 30) : IQuery<IReadOnlyList<PartnerOrderSnapshot>>;

internal sealed class PartnerListOrdersHandler(IPartnerContext partner, IOrderingPartnerGateway ordering)
    : IQueryHandler<PartnerListOrdersQuery, IReadOnlyList<PartnerOrderSnapshot>>
{
    public async Task<Result<IReadOnlyList<PartnerOrderSnapshot>>> Handle(PartnerListOrdersQuery request, CancellationToken cancellationToken)
    {
        var p = partner.Require();
        if (!p.HasScope(PartnerScopeNames.OrdersRead) && !p.HasScope(PartnerScopeNames.OrdersWrite))
        {
            return PartnersErrors.ScopeRequired;
        }

        return Result.Success(await ordering.ListOrdersAsync(p.SellerId, request.ActiveOnly, request.Days, cancellationToken));
    }
}

public sealed record PartnerGetOrderQuery(Guid OrderId) : IQuery<PartnerOrderSnapshot>;

internal sealed class PartnerGetOrderHandler(IPartnerContext partner, IOrderingPartnerGateway ordering)
    : IQueryHandler<PartnerGetOrderQuery, PartnerOrderSnapshot>
{
    public async Task<Result<PartnerOrderSnapshot>> Handle(PartnerGetOrderQuery request, CancellationToken cancellationToken)
    {
        var p = partner.Require();
        if (!p.HasScope(PartnerScopeNames.OrdersRead) && !p.HasScope(PartnerScopeNames.OrdersWrite))
        {
            return PartnersErrors.ScopeRequired;
        }

        var order = await ordering.GetOrderAsync(p.SellerId, request.OrderId, cancellationToken);
        return order is null ? Error.NotFound("ordering.order_not_found", "Pedido não encontrado.") : order;
    }
}

public sealed record PartnerAcceptOrderCommand(Guid OrderId, int? PrepMinutes) : ICommand<PartnerOrderSnapshot>;

internal sealed class PartnerAcceptOrderHandler(IPartnerContext partner, IOrderingPartnerGateway ordering, IAuditTrail audit)
    : ICommandHandler<PartnerAcceptOrderCommand, PartnerOrderSnapshot>
{
    public async Task<Result<PartnerOrderSnapshot>> Handle(PartnerAcceptOrderCommand request, CancellationToken cancellationToken)
    {
        var p = partner.Require();
        if (!p.HasScope(PartnerScopeNames.OrdersWrite))
        {
            return PartnersErrors.ScopeRequired;
        }

        var res = await ordering.AcceptOrderAsync(p.SellerId, request.OrderId, p.ApplicationId, request.PrepMinutes, cancellationToken);
        if (res.IsSuccess)
        {
            audit.Record(new AuditChange(p.SellerId, "order", request.OrderId, "partner.order_accepted", null, new Dictionary<string, string?> { ["application"] = p.ApplicationName }));
        }

        return res;
    }
}

public sealed record PartnerRejectOrderCommand(Guid OrderId, string Reason) : ICommand<PartnerOrderSnapshot>;

internal sealed class PartnerRejectOrderHandler(IPartnerContext partner, IOrderingPartnerGateway ordering, IAuditTrail audit)
    : ICommandHandler<PartnerRejectOrderCommand, PartnerOrderSnapshot>
{
    public async Task<Result<PartnerOrderSnapshot>> Handle(PartnerRejectOrderCommand request, CancellationToken cancellationToken)
    {
        var p = partner.Require();
        if (!p.HasScope(PartnerScopeNames.OrdersWrite))
        {
            return PartnersErrors.ScopeRequired;
        }

        var res = await ordering.RejectOrderAsync(p.SellerId, request.OrderId, p.ApplicationId, request.Reason, cancellationToken);
        if (res.IsSuccess)
        {
            audit.Record(new AuditChange(p.SellerId, "order", request.OrderId, "partner.order_rejected", null, new Dictionary<string, string?> { ["application"] = p.ApplicationName, ["reason"] = request.Reason }));
        }

        return res;
    }
}

public sealed record PartnerAdvanceOrderStatusCommand(Guid OrderId, string Status, string? PickupCode) : ICommand<PartnerOrderSnapshot>;

internal sealed class PartnerAdvanceOrderStatusHandler(IPartnerContext partner, IOrderingPartnerGateway ordering)
    : ICommandHandler<PartnerAdvanceOrderStatusCommand, PartnerOrderSnapshot>
{
    public async Task<Result<PartnerOrderSnapshot>> Handle(PartnerAdvanceOrderStatusCommand request, CancellationToken cancellationToken)
    {
        var p = partner.Require();
        if (!p.HasScope(PartnerScopeNames.OrdersWrite))
        {
            return PartnersErrors.ScopeRequired;
        }

        return await ordering.AdvanceStatusAsync(p.SellerId, request.OrderId, p.ApplicationId, request.Status, request.PickupCode, cancellationToken);
    }
}

public sealed record PartnerSetFiscalKeyCommand(Guid OrderId, string FiscalKey) : ICommand<PartnerOrderSnapshot>;

internal sealed class PartnerSetFiscalKeyHandler(IPartnerContext partner, IOrderingPartnerGateway ordering)
    : ICommandHandler<PartnerSetFiscalKeyCommand, PartnerOrderSnapshot>
{
    public async Task<Result<PartnerOrderSnapshot>> Handle(PartnerSetFiscalKeyCommand request, CancellationToken cancellationToken)
    {
        var p = partner.Require();
        if (!p.HasScope(PartnerScopeNames.OrdersWrite))
        {
            return PartnersErrors.ScopeRequired;
        }

        return await ordering.SetFiscalKeyAsync(p.SellerId, request.OrderId, p.ApplicationId, request.FiscalKey, cancellationToken);
    }
}

public sealed record PartnerGetStoreStatusQuery : IQuery<StoreStatusRef>;

internal sealed class PartnerGetStoreStatusHandler(IPartnerContext partner, IStoreAvailability availability)
    : IQueryHandler<PartnerGetStoreStatusQuery, StoreStatusRef>
{
    public async Task<Result<StoreStatusRef>> Handle(PartnerGetStoreStatusQuery request, CancellationToken cancellationToken)
    {
        var p = partner.Require();
        if (!p.HasScope(PartnerScopeNames.StoreWrite) && !p.HasScope(PartnerScopeNames.OrdersRead))
        {
            return PartnersErrors.ScopeRequired;
        }

        return await availability.GetStatusAsync(p.SellerId, cancellationToken);
    }
}

public sealed record PartnerSetStoreStatusCommand(string Action, int? PauseMinutes, string? Reason) : ICommand<StoreStatusRef>;

internal sealed class PartnerSetStoreStatusHandler(IPartnerContext partner, ISellerPartnerGateway sellers)
    : ICommandHandler<PartnerSetStoreStatusCommand, StoreStatusRef>
{
    public async Task<Result<StoreStatusRef>> Handle(PartnerSetStoreStatusCommand request, CancellationToken cancellationToken)
    {
        var p = partner.Require();
        if (!p.HasScope(PartnerScopeNames.StoreWrite))
        {
            return PartnersErrors.ScopeRequired;
        }

        return await sellers.SetStatusAsync(p.SellerId, request.Action, request.PauseMinutes, request.Reason, cancellationToken);
    }
}

public sealed record PartnerGetFinanceStatementQuery(string? Month) : IQuery<PartnerFinanceStatementSnapshot>;

internal sealed class PartnerGetFinanceStatementHandler(IPartnerContext partner, IFinancePartnerGateway finance)
    : IQueryHandler<PartnerGetFinanceStatementQuery, PartnerFinanceStatementSnapshot>
{
    public async Task<Result<PartnerFinanceStatementSnapshot>> Handle(PartnerGetFinanceStatementQuery request, CancellationToken cancellationToken)
    {
        var p = partner.Require();
        if (!p.HasScope(PartnerScopeNames.FinanceRead))
        {
            return PartnersErrors.ScopeRequired;
        }

        return await finance.GetStatementAsync(p.SellerId, request.Month, cancellationToken);
    }
}
