using System.Collections.Concurrent;
using Microsoft.Extensions.DependencyInjection;
using Mawi.Market.SharedKernel.Results;

namespace Mawi.Market.Application.Messaging;

/// <summary>
/// Despacha comandos e consultas para seus handlers, passando pelos behaviors.
/// Implementação própria e simples (ADR-000d): sem dependência do MediatR.
/// </summary>
public interface IDispatcher
{
    Task<TResponse> Send<TResponse>(IRequest<TResponse> request, CancellationToken cancellationToken = default)
        where TResponse : Result;
}

internal sealed class Dispatcher(IServiceProvider serviceProvider) : IDispatcher
{
    private static readonly ConcurrentDictionary<Type, object> Wrappers = new();

    public Task<TResponse> Send<TResponse>(IRequest<TResponse> request, CancellationToken cancellationToken = default)
        where TResponse : Result
    {
        ArgumentNullException.ThrowIfNull(request);
        var wrapper = (RequestHandlerWrapper<TResponse>)Wrappers.GetOrAdd(
            request.GetType(),
            static type => Activator.CreateInstance(
                typeof(RequestHandlerWrapperImpl<,>).MakeGenericType(type, typeof(TResponse)))!);

        return wrapper.Handle(request, serviceProvider, cancellationToken);
    }
}

internal abstract class RequestHandlerWrapper<TResponse>
    where TResponse : Result
{
    public abstract Task<TResponse> Handle(IRequest<TResponse> request, IServiceProvider services, CancellationToken cancellationToken);
}

internal sealed class RequestHandlerWrapperImpl<TRequest, TResponse> : RequestHandlerWrapper<TResponse>
    where TRequest : IRequest<TResponse>
    where TResponse : Result
{
    public override Task<TResponse> Handle(IRequest<TResponse> request, IServiceProvider services, CancellationToken cancellationToken)
    {
        var typed = (TRequest)request;
        var handler = services.GetService<IRequestHandler<TRequest, TResponse>>()
            ?? throw new InvalidOperationException($"Nenhum handler registrado para {typeof(TRequest).Name}.");

        RequestHandlerDelegate<TResponse> pipeline = () => handler.Handle(typed, cancellationToken);

        // Behaviors registrados primeiro executam por fora (mais externos).
        foreach (var behavior in services.GetServices<IPipelineBehavior<TRequest, TResponse>>().Reverse())
        {
            var next = pipeline;
            pipeline = () => behavior.Handle(typed, next, cancellationToken);
        }

        return pipeline();
    }
}
