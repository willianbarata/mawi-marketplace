using Mawi.Market.SharedKernel.Domain;
using Mawi.Market.SharedKernel.Results;

namespace Mawi.Market.Modules.Ordering.Domain;

/// <summary>Modo de atendimento de cada grupo de loja no marketplace (SPEC-MKT-001 RN-MKT1-01).</summary>
public enum FulfillmentMode
{
    Delivery = 0,
    Pickup = 1,
}

public sealed record MarketCartLine(
    Guid Id,
    Guid SellerId,
    Guid ProductId,
    Guid VariantId,
    string Name,
    string? VariantName,
    int Quantity,
    string? Notes);

/// <summary>Carrinho multi-loja de Lojas (SPEC-MKT-001). Id = conta do consumidor; agrupa até 10 lojas com modo entrega/retirada por loja.</summary>
public sealed class MarketCart : AggregateRoot<Guid>
{
    public const int MaxStores = 10;
    public const int MaxLines = 50;
    public const int MaxQuantity = 50;
    public const int NotesMaxLength = 140;

    private MarketCart()
    {
    }

    private MarketCart(Guid customerId)
        : base(customerId)
    {
    }

    public List<MarketCartLine> Lines { get; private set; } = [];

    public Dictionary<Guid, FulfillmentMode> Fulfillments { get; private set; } = [];

    public static MarketCart For(Guid customerId) => new(customerId);

    public FulfillmentMode FulfillmentFor(Guid sellerId) =>
        Fulfillments.TryGetValue(sellerId, out var mode) ? mode : FulfillmentMode.Delivery;

    public Result<MarketCartLine> Put(MarketCartLine line)
    {
        if (line.Quantity is < 1 or > MaxQuantity)
        {
            return OrderingErrors.QuantityInvalid;
        }

        if (line.Notes is { Length: > NotesMaxLength })
        {
            return OrderingErrors.NotesTooLong;
        }

        var lines = Lines.ToList();
        var existingIndex = lines.FindIndex(l => l.Id == line.Id);
        if (existingIndex < 0)
        {
            existingIndex = lines.FindIndex(l => l.SellerId == line.SellerId && l.ProductId == line.ProductId && l.VariantId == line.VariantId);
        }

        var distinctStores = lines.Select(l => l.SellerId).ToHashSet();
        if (existingIndex < 0 && !distinctStores.Contains(line.SellerId) && distinctStores.Count >= MaxStores)
        {
            return OrderingErrors.MarketCartTooManyStores;
        }

        if (existingIndex < 0 && lines.Count >= MaxLines)
        {
            return OrderingErrors.CartTooBig;
        }

        var stored = line with
        {
            Id = existingIndex >= 0 ? lines[existingIndex].Id : (line.Id == Guid.Empty ? Ids.New() : line.Id),
            Notes = string.IsNullOrWhiteSpace(line.Notes) ? null : line.Notes.Trim(),
        };

        if (existingIndex >= 0)
        {
            lines[existingIndex] = stored;
        }
        else
        {
            lines.Add(stored);
        }

        Lines = lines;
        if (!Fulfillments.ContainsKey(line.SellerId))
        {
            Fulfillments = new Dictionary<Guid, FulfillmentMode>(Fulfillments) { [line.SellerId] = FulfillmentMode.Delivery };
        }

        return stored;
    }

    public Result Remove(Guid lineId)
    {
        var next = Lines.Where(l => l.Id != lineId).ToList();
        if (next.Count == Lines.Count)
        {
            return OrderingErrors.CartLineNotFound;
        }

        Lines = next;
        var activeStores = Lines.Select(l => l.SellerId).ToHashSet();
        Fulfillments = Fulfillments.Where(kv => activeStores.Contains(kv.Key)).ToDictionary(kv => kv.Key, kv => kv.Value);
        return Result.Success();
    }

    public void SetFulfillment(Guid sellerId, FulfillmentMode mode)
    {
        Fulfillments = new Dictionary<Guid, FulfillmentMode>(Fulfillments) { [sellerId] = mode };
    }

    public void Clear()
    {
        Lines = [];
        Fulfillments = [];
    }
}

/// <summary>Pedido-pai que agrupa 1 subpedido (Order) por loja em compras multi-loja (SPEC-MKT-001 RN-MKT1-03).</summary>
public sealed class Checkout : AggregateRoot<Guid>
{
    private Checkout()
    {
    }

    private Checkout(Guid id)
        : base(id)
    {
    }

    public Guid CustomerId { get; private set; }

    public List<Guid> OrderIds { get; private set; } = [];

    public PaymentMethod PaymentMethod { get; private set; }

    public long SubtotalCents { get; private set; }

    public long DeliveryFeeCents { get; private set; }

    public long DiscountCents { get; private set; }

    public long TotalCents { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public static Checkout Create(
        Guid id,
        Guid customerId,
        IReadOnlyList<Guid> orderIds,
        PaymentMethod method,
        long subtotalCents,
        long deliveryFeeCents,
        long discountCents,
        DateTimeOffset now) => new(id)
    {
        CustomerId = customerId,
        OrderIds = orderIds.ToList(),
        PaymentMethod = method,
        SubtotalCents = subtotalCents,
        DeliveryFeeCents = deliveryFeeCents,
        DiscountCents = discountCents,
        TotalCents = Math.Max(0, subtotalCents + deliveryFeeCents - discountCents),
        CreatedAt = now,
    };
}
