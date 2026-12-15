namespace Mawi.Market.Application.Abstractions;

/// <summary>Usuário autenticado da requisição atual.</summary>
public interface ICurrentUser
{
    Guid? UserId { get; }

    bool IsAuthenticated => UserId.HasValue;

    /// <summary>Permissão de operador MAWI (backoffice), no formato modulo.recurso.acao.</summary>
    bool HasPermission(string permission);

    /// <summary>Vendedores (lojas ou o próprio perfil de vendedor) de que o usuário faz parte.</summary>
    IReadOnlyCollection<Guid> SellerIds { get; }
}

/// <summary>
/// Vendedor em nome de quem a requisição age (cabeçalho <c>X-Seller-Id</c>, validado contra as claims do usuário).
/// Sem vendedor no contexto, nenhum recurso de vendedor é lido nem gravado.
/// </summary>
public interface ISellerContext
{
    Guid? SellerId { get; }

    Guid RequireSellerId() =>
        SellerId ?? throw new InvalidOperationException("Operação requer um vendedor no contexto.");
}

public interface ISellerContextSetter
{
    void SetSeller(Guid sellerId);

    void Clear();
}
