using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Mawi.Market.Application.Abstractions;
using Mawi.Market.SharedKernel.Results;
using Mawi.Market.Web.Http;

namespace Mawi.Market.Web.Sellers;

/// <summary>Marca o endpoint como "age em nome de um vendedor" (entra na suíte de isolamento entre vendedores).</summary>
public sealed record SellerScopedMetadata;

public static class SellerScopeExtensions
{
    public const string Header = "X-Seller-Id";

    /// <summary>
    /// Exige autenticação e o cabeçalho <c>X-Seller-Id</c> com um vendedor do qual o usuário faz parte.
    /// O vendedor vai para o <see cref="ISellerContext"/>, que filtra e trava a gravação no banco.
    /// </summary>
    public static TBuilder RequireSeller<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder =>
        builder.RequireAuthorization().WithMetadata(new SellerScopedMetadata());
}

/// <summary>Resolve o vendedor da requisição para endpoints marcados com <see cref="SellerScopedMetadata"/>.</summary>
public sealed class SellerScopeMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context, ICurrentUser user, ISellerContextSetter seller)
    {
        if (context.GetEndpoint()?.Metadata.GetMetadata<SellerScopedMetadata>() is null || user.UserId is null)
        {
            await next(context);
            return;
        }

        if (!Guid.TryParse(context.Request.Headers[SellerScopeExtensions.Header], out var sellerId))
        {
            await ResultExtensions.Problem(Error.Validation("seller.header_required", $"Envie o cabeçalho {SellerScopeExtensions.Header}.")).ExecuteAsync(context);
            return;
        }

        if (!user.SellerIds.Contains(sellerId))
        {
            await ResultExtensions.Problem(Error.Forbidden("seller.forbidden", "Você não faz parte deste vendedor.")).ExecuteAsync(context);
            return;
        }

        seller.SetSeller(sellerId);
        await next(context);
    }
}
