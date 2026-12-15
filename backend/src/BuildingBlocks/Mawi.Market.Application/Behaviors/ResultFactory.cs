using System.Collections.Concurrent;
using System.Reflection;
using Mawi.Market.SharedKernel.Results;

namespace Mawi.Market.Application.Behaviors;

/// <summary>Cria um Result de falha do tipo genérico correto (Result ou Result&lt;T&gt;).</summary>
internal static class ResultFactory
{
    private static readonly MethodInfo GenericFailure = typeof(Result)
        .GetMethods(BindingFlags.Public | BindingFlags.Static)
        .Single(m => m.Name == nameof(Result.Failure) && m.IsGenericMethodDefinition);

    private static readonly ConcurrentDictionary<Type, Func<Error, Result>> Cache = new();

    public static TResponse Failure<TResponse>(Error error)
        where TResponse : Result
    {
        if (typeof(TResponse) == typeof(Result))
        {
            return (TResponse)Result.Failure(error);
        }

        var factory = Cache.GetOrAdd(typeof(TResponse), static type =>
        {
            var valueType = type.GetGenericArguments()[0];
            var method = GenericFailure.MakeGenericMethod(valueType);
            return error => (Result)method.Invoke(null, [error])!;
        });

        return (TResponse)factory(error);
    }
}
