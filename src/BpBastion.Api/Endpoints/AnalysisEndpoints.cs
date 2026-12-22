using BpBastion.Api.Http;
using BpBastion.Api.Security;
using BpBastion.Application.Analysis;
using Microsoft.AspNetCore.Mvc;

namespace BpBastion.Api.Endpoints;

/// <summary>
/// <c>POST /api/analysis/run</c> (spec 5.4.D, 5.8): runs the ML.NET detectors for the caller on demand. The request only
/// queues a command through the bus outbox and answers 202; the Worker runs the detectors and the findings show up in
/// <c>GET /api/alerts</c>. Scoped to the authenticated user (the body cannot name another one) and rate limited.
/// </summary>
internal static class AnalysisEndpoints
{
    public const string RunRateLimitPolicy = "analysis-run";

    public static IEndpointRouteBuilder MapAnalysisEndpoints(this IEndpointRouteBuilder app)
    {
        var analysis = app.MapGroup("/api/analysis").RequireAuthorization().RequireHealthConsent().WithTags("Analysis");

        analysis.MapPost("/run", RunAsync)
            .RequireRateLimiting(RunRateLimitPolicy)
            .WithName("RunAnalysis")
            .Produces<RunAnalysisResponse>(StatusCodes.Status202Accepted)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        analysis.MapGet("/detector-comparison", CompareAsync)
            .WithName("GetDetectorComparison")
            .Produces<DetectorComparisonView>()
            .ProducesProblem(StatusCodes.Status400BadRequest);

        return app;
    }

    private static async Task<IResult> CompareAsync(
        [FromQuery(Name = "from")] DateOnly start,
        [FromQuery(Name = "to")] DateOnly end,
        CurrentUser user,
        GetDetectorComparisonHandler handler,
        CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(user.Id, start, end, cancellationToken);
        return result.IsFailure ? result.Error.ToProblem() : Results.Ok(result.Value);
    }

    private static async Task<IResult> RunAsync(
        RunAnalysisBody? body,
        CurrentUser user,
        RequestMlAnalysisHandler handler,
        CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(user.Id, body?.Days, cancellationToken);
        if (result.IsFailure)
        {
            return result.Error.ToProblem();
        }

        var accepted = result.Value;
        return Results.Accepted("/api/alerts", new RunAnalysisResponse(accepted.RequestId, accepted.From, accepted.To));
    }
}

/// <summary>Optional body; without it the configured <c>Analysis:Ml:EvaluationDays</c> apply.</summary>
internal sealed record RunAnalysisBody(int? Days);

internal sealed record RunAnalysisResponse(Guid RequestId, DateOnly From, DateOnly To);
