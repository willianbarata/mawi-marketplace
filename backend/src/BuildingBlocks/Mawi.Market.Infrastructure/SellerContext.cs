using Mawi.Market.Application.Abstractions;

namespace Mawi.Market.Infrastructure;

public sealed class SellerContext : ISellerContext, ISellerContextSetter
{
    public Guid? SellerId { get; private set; }

    public void SetSeller(Guid sellerId)
    {
        if (sellerId == Guid.Empty)
        {
            throw new ArgumentException("Vendedor inválido.", nameof(sellerId));
        }

        SellerId = sellerId;
    }

    public void Clear() => SellerId = null;
}
