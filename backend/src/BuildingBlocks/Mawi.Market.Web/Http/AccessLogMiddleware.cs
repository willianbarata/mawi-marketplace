using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Mawi.Market.Application.Abstractions;
using Mawi.Market.Web.Auth;

namespace Mawi.Market.Web.Http;

/// <summary>Registra todo acesso autenticado (RN-AUD-01). A gravação é em lote, fora do caminho da resposta.</summary>
public sealed class AccessLogMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context)
    {
        await next(context);

        if (Guid.TryParse(context.User.FindFirst(MawiClaims.UserId)?.Value, out var accountId))
        {
            context.RequestServices.GetService<IAccessLog>()?.Record(accountId, $"{context.Request.Method} {context.Request.Path}");
        }
    }
}
