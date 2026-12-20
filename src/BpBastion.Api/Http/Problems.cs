using BpBastion.Domain.Common;
using Microsoft.AspNetCore.Mvc;

namespace BpBastion.Api.Http;

/// <summary>Builds RFC 9457 problem documents with the stable codes of ADR 0005.</summary>
internal static class Problems
{
    public const string TypePrefix = "urn:bpbastion:error:";

    public static ProblemDetails Create(int status, string code, string title) => new()
    {
        Type = TypePrefix + code,
        Title = title,
        Status = status,
        Extensions = { ["code"] = code },
    };

    public static IResult ToProblem(this Error error)
    {
        ArgumentNullException.ThrowIfNull(error);
        var status = error.Type switch
        {
            ErrorType.Validation => StatusCodes.Status400BadRequest,
            ErrorType.NotFound => StatusCodes.Status404NotFound,
            ErrorType.Conflict => StatusCodes.Status409Conflict,
            ErrorType.Unauthorized => StatusCodes.Status401Unauthorized,
            _ => StatusCodes.Status500InternalServerError,
        };

        return Results.Problem(Create(status, error.Code, error.Description));
    }
}

internal static class ProblemCodes
{
    public const string Malformed = "request.malformed";
    public const string TooLarge = "request.too_large";
    public const string Concurrency = "concurrency.conflict";
    public const string RateLimited = "rate_limit.exceeded";
    public const string Unexpected = "server.unexpected";
}
