using BpBastion.Application.Abstractions;
using Microsoft.AspNetCore.Diagnostics;

namespace BpBastion.Api.Http;

/// <summary>
/// Turns unexpected failures into ProblemDetails. Nothing from the exception (message, stack, inner exceptions)
/// reaches the response or the log: messages can carry request values, and request values are health data.
/// Only the exception type and the trace id are logged.
/// </summary>
internal sealed partial class GlobalExceptionHandler(
    IProblemDetailsService problemDetails,
    ILogger<GlobalExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        if (exception is OperationCanceledException && httpContext.RequestAborted.IsCancellationRequested)
        {
            return true; // The client went away; there is nobody to answer.
        }

        var problem = exception switch
        {
            ConcurrencyConflictException => Problems.Create(
                StatusCodes.Status409Conflict,
                ProblemCodes.Concurrency,
                "The data was changed by another request. Reload and try again."),
            BadHttpRequestException { StatusCode: StatusCodes.Status413PayloadTooLarge } => Problems.Create(
                StatusCodes.Status413PayloadTooLarge,
                ProblemCodes.TooLarge,
                "The request body is too large."),
            BadHttpRequestException bad => Problems.Create(
                bad.StatusCode,
                ProblemCodes.Malformed,
                "The request is malformed or has missing, unknown or invalid fields."),
            _ => Problems.Create(
                StatusCodes.Status500InternalServerError,
                ProblemCodes.Unexpected,
                "An unexpected error occurred."),
        };

        if (problem.Status == StatusCodes.Status500InternalServerError)
        {
            LogUnexpected(logger, exception.GetType().FullName ?? "unknown", httpContext.TraceIdentifier);
        }

        httpContext.Response.StatusCode = problem.Status!.Value;
        return await problemDetails.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            ProblemDetails = problem,
        });
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Unhandled {ExceptionType} (trace {TraceId}).")]
    private static partial void LogUnexpected(ILogger logger, string exceptionType, string traceId);
}
