using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Mawi.Market.Web.Http;

/// <summary>Exceções não tratadas viram ProblemDetails sem detalhes internos (nada de stack trace para o cliente).</summary>
public sealed class GlobalExceptionHandler(ILogger<GlobalExceptionHandler> logger, IProblemDetailsService problemDetails, IHostEnvironment environment) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        var (status, code, title) = exception switch
        {
            DbUpdateConcurrencyException => (StatusCodes.Status409Conflict, "concurrency.conflict", "O registro foi alterado por outra pessoa. Recarregue e tente de novo."),
            BadHttpRequestException => (StatusCodes.Status400BadRequest, "request.invalid", "Requisição inválida."),
            _ => (StatusCodes.Status500InternalServerError, "internal.error", "Ocorreu um erro inesperado. Nossa equipe foi notificada."),
        };

        if (status >= 500)
        {
            logger.LogError(exception, "Erro não tratado em {Method} {Path}", httpContext.Request.Method, httpContext.Request.Path);
        }

        httpContext.Response.StatusCode = status;
        var problem = new ProblemDetails { Status = status, Title = title, Type = $"https://docs.mawi.app/errors/{code}" };
        problem.Extensions["code"] = code;
        problem.Extensions["traceId"] = httpContext.TraceIdentifier;
        if (environment.IsDevelopment() || environment.IsEnvironment("Testing"))
        {
            // Somente em desenvolvimento/testes: nunca expor detalhes em produção.
            problem.Detail = exception.ToString();
        }
        return await problemDetails.TryWriteAsync(new ProblemDetailsContext { HttpContext = httpContext, ProblemDetails = problem, Exception = exception });
    }
}
