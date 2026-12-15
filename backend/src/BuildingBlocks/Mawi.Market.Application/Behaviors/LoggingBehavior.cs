using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Mawi.Market.Application.Messaging;
using Mawi.Market.SharedKernel.Results;

namespace Mawi.Market.Application.Behaviors;

/// <summary>Registra duração e resultado de cada comando/consulta (sem dados sensíveis).</summary>
internal sealed class LoggingBehavior<TRequest, TResponse>(ILogger<LoggingBehavior<TRequest, TResponse>> logger)
    : IPipelineBehavior<TRequest, TResponse>
    where TRequest : IRequest<TResponse>
    where TResponse : Result
{
    public async Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken cancellationToken)
    {
        var name = typeof(TRequest).Name;
        var stopwatch = Stopwatch.StartNew();
        try
        {
            var response = await next();
            stopwatch.Stop();
            if (response.IsSuccess)
            {
                logger.LogDebug("{Request} concluído em {ElapsedMs} ms", name, stopwatch.ElapsedMilliseconds);
            }
            else
            {
                logger.LogInformation(
                    "{Request} falhou em {ElapsedMs} ms com {ErrorCode}",
                    name,
                    stopwatch.ElapsedMilliseconds,
                    response.Error.Code);
            }

            return response;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "{Request} lançou exceção após {ElapsedMs} ms", name, stopwatch.ElapsedMilliseconds);
            throw;
        }
    }
}
