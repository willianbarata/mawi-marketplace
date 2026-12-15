using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Mawi.Market.SharedKernel.Results;

namespace Mawi.Market.Web.Http;

/// <summary>Converte Result em respostas HTTP com ProblemDetails (RFC 9457) e código estável.</summary>
public static class ResultExtensions
{
    public static IResult ToHttp(this Result result) =>
        result.IsSuccess ? TypedResults.NoContent() : Problem(result.Error);

    public static IResult ToHttp<T>(this Result<T> result) =>
        result.IsSuccess ? TypedResults.Ok(result.Value) : Problem(result.Error);

    public static IResult ToCreated<T>(this Result<T> result, Func<T, string> location) =>
        result.IsSuccess ? TypedResults.Created(location(result.Value), result.Value) : Problem(result.Error);

    public static IResult Problem(Error error)
    {
        var status = error.Type switch
        {
            ErrorType.Validation => StatusCodes.Status400BadRequest,
            ErrorType.NotFound => StatusCodes.Status404NotFound,
            ErrorType.Conflict => StatusCodes.Status409Conflict,
            ErrorType.Forbidden => StatusCodes.Status403Forbidden,
            ErrorType.Unauthorized => StatusCodes.Status401Unauthorized,
            ErrorType.TooManyRequests => StatusCodes.Status429TooManyRequests,
            _ => StatusCodes.Status422UnprocessableEntity,
        };

        var problem = new ProblemDetails
        {
            Status = status,
            Title = error.Message,
            Type = $"https://docs.mawi.app/errors/{error.Code}",
        };
        problem.Extensions["code"] = error.Code;
        if (error.FieldErrors is not null)
        {
            problem.Extensions["errors"] = error.FieldErrors;
        }

        return TypedResults.Problem(problem);
    }
}
