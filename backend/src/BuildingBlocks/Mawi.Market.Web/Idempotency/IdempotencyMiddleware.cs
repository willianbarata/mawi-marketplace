using System.Security.Cryptography;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Mawi.Market.Application.Abstractions;
using Mawi.Market.Infrastructure.Idempotency;
using Mawi.Market.SharedKernel.Results;
using Mawi.Market.Web.Http;

namespace Mawi.Market.Web.Idempotency;

public sealed record IdempotentMetadata(bool Required);

public static class IdempotencyEndpointExtensions
{
    /// <summary>
    /// Marca o endpoint como idempotente pelo cabeçalho <c>Idempotency-Key</c>.
    /// Obrigatório em pagamentos, checkout e webhooks.
    /// </summary>
    public static TBuilder WithIdempotency<TBuilder>(this TBuilder builder, bool required = true)
        where TBuilder : IEndpointConventionBuilder =>
        builder.WithMetadata(new IdempotentMetadata(required));
}

/// <summary>
/// Repete a resposta original para a mesma chave (mesmo usuário e mesmo corpo), devolve 409 se a
/// primeira ainda estiver em andamento e 422 se a chave for reutilizada com outro corpo.
/// </summary>
public sealed class IdempotencyMiddleware(RequestDelegate next)
{
    public const string Header = "Idempotency-Key";

    public async Task InvokeAsync(HttpContext context, ICurrentUser user, IIdempotencyStore store)
    {
        var metadata = context.GetEndpoint()?.Metadata.GetMetadata<IdempotentMetadata>();
        if (metadata is null || !HttpMethods.IsPost(context.Request.Method) && !HttpMethods.IsPatch(context.Request.Method) && !HttpMethods.IsPut(context.Request.Method))
        {
            await next(context);
            return;
        }

        var key = context.Request.Headers[Header].ToString();
        if (string.IsNullOrWhiteSpace(key))
        {
            if (metadata.Required)
            {
                await ResultExtensions.Problem(Error.Validation("idempotency.key_required", $"Envie o cabeçalho {Header}.")).ExecuteAsync(context);
                return;
            }

            await next(context);
            return;
        }

        if (key.Length > 100 || user.UserId is not { } scopeId)
        {
            await ResultExtensions.Problem(Error.Validation("idempotency.key_invalid", "Chave de idempotência inválida.")).ExecuteAsync(context);
            return;
        }

        context.Request.EnableBuffering();
        var hash = Convert.ToHexString(await SHA256.HashDataAsync(context.Request.Body, context.RequestAborted));
        context.Request.Body.Position = 0;
        var routeHash = Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(context.Request.Path + "|" + hash)));

        var (result, record) = await store.TryStartAsync(scopeId, key, routeHash, context.RequestAborted);
        switch (result)
        {
            case IdempotencyStartResult.Completed:
                context.Response.StatusCode = record!.StatusCode ?? StatusCodes.Status200OK;
                context.Response.ContentType = record.ContentType;
                context.Response.Headers["Idempotent-Replayed"] = "true";
                if (record.Body is { Length: > 0 })
                {
                    await context.Response.Body.WriteAsync(record.Body, context.RequestAborted);
                }

                return;
            case IdempotencyStartResult.InProgress:
                await ResultExtensions.Problem(Error.Conflict("idempotency.in_progress", "Uma requisição com esta chave ainda está em processamento.")).ExecuteAsync(context);
                return;
            case IdempotencyStartResult.KeyReusedWithDifferentRequest:
                await ResultExtensions.Problem(Error.Failure("idempotency.key_reused", "Esta chave já foi usada com outra requisição.")).ExecuteAsync(context);
                return;
        }

        var originalBody = context.Response.Body;
        await using var buffer = new MemoryStream();
        context.Response.Body = buffer;
        try
        {
            await next(context);
            buffer.Position = 0;
            await buffer.CopyToAsync(originalBody, context.RequestAborted);

            if (context.Response.StatusCode < 500)
            {
                await store.CompleteAsync(scopeId, key, context.Response.StatusCode, context.Response.ContentType, buffer.ToArray(), CancellationToken.None);
            }
            else
            {
                await store.ReleaseAsync(scopeId, key, CancellationToken.None);
            }
        }
        catch
        {
            await store.ReleaseAsync(scopeId, key, CancellationToken.None);
            throw;
        }
        finally
        {
            context.Response.Body = originalBody;
        }
    }
}
