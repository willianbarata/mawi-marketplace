using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.OutputCaching;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Primitives;

namespace Mawi.Market.Web.Http;

/// <summary>
/// Cache de saída das rotas públicas (o mesmo papel da CDN, também na frente da API). A resposta não depende de quem pede,
/// então vale também com o cabeçalho Authorization (o app manda o token em toda chamada). Só guarda 200.
/// Medido no teste de carga "sexta à noite" (e2e/load/friday-night.mjs).
/// </summary>
public static class PublicCache
{
    /// <summary>2 s: cardápio e loja (esgotado e pausa chegam em até 5 s com o max-age=3 do navegador — CA-CAT-05).</summary>
    public const string Short = "public-short";

    /// <summary>60 s: cidades atendidas.</summary>
    public const string Long = "public-long";

    /// <summary>PublicCache:ShortSeconds / LongSeconds; 0 desliga (a suíte de testes lê e grava no mesmo segundo).</summary>
    internal static IServiceCollection AddPublicCache(this IServiceCollection services, IConfiguration configuration) =>
        services.AddOutputCache(options =>
        {
            options.AddPolicy(Short, new Policy(TimeSpan.FromSeconds(configuration.GetValue("PublicCache:ShortSeconds", 2))));
            options.AddPolicy(Long, new Policy(TimeSpan.FromSeconds(configuration.GetValue("PublicCache:LongSeconds", 60))));
        });

    private sealed class Policy(TimeSpan duration) : IOutputCachePolicy
    {
        public ValueTask CacheRequestAsync(OutputCacheContext context, CancellationToken cancellation)
        {
            var get = duration > TimeSpan.Zero && (HttpMethods.IsGet(context.HttpContext.Request.Method) || HttpMethods.IsHead(context.HttpContext.Request.Method));
            context.EnableOutputCaching = get;
            context.AllowCacheLookup = get;
            context.AllowCacheStorage = get;
            context.AllowLocking = true;
            context.ResponseExpirationTimeSpan = duration;
            context.CacheVaryByRules.QueryKeys = new StringValues("*");
            return ValueTask.CompletedTask;
        }

        public ValueTask ServeFromCacheAsync(OutputCacheContext context, CancellationToken cancellation) => ValueTask.CompletedTask;

        public ValueTask ServeResponseAsync(OutputCacheContext context, CancellationToken cancellation)
        {
            if (context.HttpContext.Response.StatusCode != StatusCodes.Status200OK)
            {
                context.AllowCacheStorage = false;
            }

            return ValueTask.CompletedTask;
        }
    }
}
