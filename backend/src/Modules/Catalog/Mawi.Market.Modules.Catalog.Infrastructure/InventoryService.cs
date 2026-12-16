using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Mawi.Market.Modules.Catalog.Contracts;
using Mawi.Market.Modules.Catalog.Domain;
using Mawi.Market.Modules.Catalog.Infrastructure.Persistence;
using Mawi.Market.SharedKernel.Domain;
using Mawi.Market.SharedKernel.Results;
using Mawi.Market.SharedKernel.Time;

namespace Mawi.Market.Modules.Catalog.Infrastructure;

/// <summary>
/// Controle atômico de reserva de estoque de varejo no PostgreSQL (SPEC-CAT-002 RN-CAT2-06, CA-CAT2-05/06).
/// Usa UPDATE condicional com trava por linha ordenada por VariantId (evita deadlocks e garante estoque nunca negativo).
/// </summary>
internal sealed class InventoryService(CatalogDbContext db, IClock clock, ILogger<InventoryService> logger) : IInventoryService
{
    public async Task<Result> ReserveAsync(Guid orderId, Guid sellerId, IReadOnlyList<StockReservationLine> lines, DateTimeOffset expiresAt, CancellationToken cancellationToken)
    {
        if (lines.Count == 0)
        {
            return Result.Success();
        }

        // Agrupa quantidades repetidas e ordena por VariantId para evitar deadlocks entre pedidos simultâneos.
        var grouped = lines
            .GroupBy(l => l.VariantId)
            .Select(g => (VariantId: g.Key, Quantity: g.Sum(x => x.Quantity)))
            .OrderBy(x => x.VariantId)
            .ToList();

        var now = clock.UtcNow;
        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            // Idempotência: se o pedido já possui reservas gravadas, não reserva novamente.
            var already = await db.StockReservations.IgnoreQueryFilters()
                .AnyAsync(r => r.OrderId == orderId, cancellationToken);
            if (already)
            {
                await tx.CommitAsync(cancellationToken);
                return Result.Success();
            }

            foreach (var (variantId, quantity) in grouped)
            {
                if (quantity <= 0)
                {
                    await tx.RollbackAsync(cancellationToken);
                    return CatalogErrors.InvalidVariant;
                }

                var updated = await db.Database.ExecuteSqlInterpolatedAsync($"""
                    UPDATE catalog.product_variants
                    SET stock_reserved = stock_reserved + {quantity}
                    WHERE id = {variantId}
                      AND seller_id = {sellerId}
                      AND active = TRUE
                      AND (stock_on_hand - stock_reserved) >= {quantity}
                    """, cancellationToken);

                if (updated != 1)
                {
                    await tx.RollbackAsync(cancellationToken);
                    logger.LogInformation("Reserva de estoque negada: pedido {OrderId}, variação {VariantId}, qtd {Qty}", orderId, variantId, quantity);
                    return CatalogErrors.OutOfStock;
                }

                var resId = Ids.New();
                await db.Database.ExecuteSqlInterpolatedAsync($"""
                    INSERT INTO catalog.stock_reservations
                        (id, seller_id, order_id, variant_id, quantity, status, expires_at, created_at, updated_at)
                    VALUES
                        ({resId}, {sellerId}, {orderId}, {variantId}, {quantity}, {"Reserved"}, {expiresAt}, {now}, {now})
                    """, cancellationToken);
            }

            await tx.CommitAsync(cancellationToken);
            logger.LogInformation("Estoque reservado: pedido {OrderId}, {Count} variações", orderId, grouped.Count);
            return Result.Success();
        }
        catch
        {
            await tx.RollbackAsync(cancellationToken);
            throw;
        }
    }

    public async Task CommitAsync(Guid orderId, CancellationToken cancellationToken)
    {
        var now = clock.UtcNow;
        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            var rows = await db.StockReservations
                .FromSqlInterpolated($"""
                    SELECT * FROM catalog.stock_reservations
                    WHERE order_id = {orderId} AND status = {"Reserved"}
                    ORDER BY variant_id
                    FOR UPDATE
                    """)
                .IgnoreQueryFilters()
                .AsNoTracking()
                .ToListAsync(cancellationToken);

            if (rows.Count == 0)
            {
                await tx.CommitAsync(cancellationToken);
                return;
            }

            foreach (var row in rows)
            {
                await db.Database.ExecuteSqlInterpolatedAsync($"""
                    UPDATE catalog.product_variants
                    SET stock_on_hand = GREATEST(0, stock_on_hand - {row.Quantity}),
                        stock_reserved = GREATEST(0, stock_reserved - {row.Quantity})
                    WHERE id = {row.VariantId}
                    """, cancellationToken);

                await db.Database.ExecuteSqlInterpolatedAsync($"""
                    UPDATE catalog.stock_reservations
                    SET status = {"Committed"}, updated_at = {now}
                    WHERE id = {row.Id}
                    """, cancellationToken);
            }

            await tx.CommitAsync(cancellationToken);
            logger.LogInformation("Reserva de estoque confirmada: pedido {OrderId}, {Count} variações", orderId, rows.Count);
        }
        catch
        {
            await tx.RollbackAsync(cancellationToken);
            throw;
        }
    }

    public async Task ReleaseAsync(Guid orderId, CancellationToken cancellationToken)
    {
        var now = clock.UtcNow;
        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            var rows = await db.StockReservations
                .FromSqlInterpolated($"""
                    SELECT * FROM catalog.stock_reservations
                    WHERE order_id = {orderId} AND status IN ({"Reserved"}, {"Committed"})
                    ORDER BY variant_id
                    FOR UPDATE
                    """)
                .IgnoreQueryFilters()
                .AsNoTracking()
                .ToListAsync(cancellationToken);

            if (rows.Count == 0)
            {
                await tx.CommitAsync(cancellationToken);
                return;
            }

            foreach (var row in rows)
            {
                if (row.Status == StockReservationStatus.Reserved)
                {
                    await db.Database.ExecuteSqlInterpolatedAsync($"""
                        UPDATE catalog.product_variants
                        SET stock_reserved = GREATEST(0, stock_reserved - {row.Quantity})
                        WHERE id = {row.VariantId}
                        """, cancellationToken);

                    await db.Database.ExecuteSqlInterpolatedAsync($"""
                        UPDATE catalog.stock_reservations
                        SET status = {"Released"}, updated_at = {now}
                        WHERE id = {row.Id}
                        """, cancellationToken);
                }
                else if (row.Status == StockReservationStatus.Committed)
                {
                    await db.Database.ExecuteSqlInterpolatedAsync($"""
                        UPDATE catalog.product_variants
                        SET stock_on_hand = stock_on_hand + {row.Quantity}
                        WHERE id = {row.VariantId}
                        """, cancellationToken);

                    await db.Database.ExecuteSqlInterpolatedAsync($"""
                        UPDATE catalog.stock_reservations
                        SET status = {"Restocked"}, updated_at = {now}
                        WHERE id = {row.Id}
                        """, cancellationToken);
                }
            }

            await tx.CommitAsync(cancellationToken);
            logger.LogInformation("Reserva de estoque liberada: pedido {OrderId}, {Count} variações", orderId, rows.Count);
        }
        catch
        {
            await tx.RollbackAsync(cancellationToken);
            throw;
        }
    }

    public async Task RestockAsync(Guid sellerId, IReadOnlyList<StockReservationLine> lines, CancellationToken cancellationToken)
    {
        if (lines.Count == 0)
        {
            return;
        }

        var grouped = lines
            .Where(l => l.Quantity > 0)
            .GroupBy(l => l.VariantId)
            .Select(g => (VariantId: g.Key, Quantity: g.Sum(x => x.Quantity)))
            .OrderBy(x => x.VariantId)
            .ToList();

        if (grouped.Count == 0)
        {
            return;
        }

        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            foreach (var (variantId, quantity) in grouped)
            {
                await db.Database.ExecuteSqlInterpolatedAsync($"""
                    UPDATE catalog.product_variants
                    SET stock_on_hand = stock_on_hand + {quantity}
                    WHERE id = {variantId} AND seller_id = {sellerId}
                    """, cancellationToken);
            }

            await tx.CommitAsync(cancellationToken);
            logger.LogInformation("Estoque reposto por devolução: loja {SellerId}, {Count} variações", sellerId, grouped.Count);
        }
        catch
        {
            await tx.RollbackAsync(cancellationToken);
            throw;
        }
    }
}

/// <summary>Job de segurança: libera reservas ainda em estado Reserved cujo prazo expirou (RN-CAT2-06).</summary>
internal sealed class StockReservationExpirationJob(IServiceScopeFactory scopes, IClock clock, ILogger<StockReservationExpirationJob> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(60));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await ReleaseExpiredOnceAsync(scopes, clock.UtcNow, logger, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Erro ao expirar reservas de estoque");
            }
        }
    }

    internal static async Task<int> ReleaseExpiredOnceAsync(IServiceScopeFactory scopes, DateTimeOffset now, ILogger logger, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();
        var expiredOrderIds = await db.StockReservations
            .IgnoreQueryFilters()
            .Where(r => r.Status == StockReservationStatus.Reserved && r.ExpiresAt <= now)
            .Select(r => r.OrderId)
            .Distinct()
            .Take(100)
            .ToListAsync(ct);

        if (expiredOrderIds.Count == 0)
        {
            return 0;
        }

        var inventory = scope.ServiceProvider.GetRequiredService<IInventoryService>();
        foreach (var orderId in expiredOrderIds)
        {
            await inventory.ReleaseAsync(orderId, ct);
        }

        logger.LogInformation("Reservas de estoque expiradas liberadas: {Count} pedido(s)", expiredOrderIds.Count);
        return expiredOrderIds.Count;
    }
}
