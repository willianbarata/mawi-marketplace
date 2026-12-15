using Mawi.Market.SharedKernel.Results;

namespace Mawi.Market.Application.Messaging;

/// <summary>Requisição despachada pelo <see cref="IDispatcher"/>. Sempre retorna um Result.</summary>
public interface IRequest<TResponse>
    where TResponse : Result
{
}

/// <summary>Comando que altera estado e não retorna valor.</summary>
public interface ICommand : IRequest<Result>
{
}

/// <summary>Comando que altera estado e retorna um valor (ex.: Id criado).</summary>
public interface ICommand<TValue> : IRequest<Result<TValue>>
{
}

/// <summary>Consulta somente leitura.</summary>
public interface IQuery<TValue> : IRequest<Result<TValue>>
{
}

public interface IRequestHandler<in TRequest, TResponse>
    where TRequest : IRequest<TResponse>
    where TResponse : Result
{
    Task<TResponse> Handle(TRequest request, CancellationToken cancellationToken);
}

public interface ICommandHandler<in TCommand> : IRequestHandler<TCommand, Result>
    where TCommand : ICommand
{
}

public interface ICommandHandler<in TCommand, TValue> : IRequestHandler<TCommand, Result<TValue>>
    where TCommand : ICommand<TValue>
{
}

public interface IQueryHandler<in TQuery, TValue> : IRequestHandler<TQuery, Result<TValue>>
    where TQuery : IQuery<TValue>
{
}

public delegate Task<TResponse> RequestHandlerDelegate<TResponse>();

/// <summary>Comportamento transversal executado em volta dos handlers (log, validação...).</summary>
public interface IPipelineBehavior<in TRequest, TResponse>
    where TRequest : IRequest<TResponse>
    where TResponse : Result
{
    Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken cancellationToken);
}
