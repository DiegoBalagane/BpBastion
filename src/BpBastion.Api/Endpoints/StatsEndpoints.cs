using BpBastion.Api.Http;
using BpBastion.Api.Security;
using BpBastion.Application.Statistics;
using Microsoft.AspNetCore.Mvc;

namespace BpBastion.Api.Endpoints;

/// <summary>
/// Chart and statistics reads (spec 5.8). The user always comes from the authenticated principal; the range is
/// bounded by <see cref="StatsLimits"/>. Responses carry <c>Cache-Control: private, no-store</c> from the
/// global security-headers middleware.
/// </summary>
internal static class StatsEndpoints
{
    public static IEndpointRouteBuilder MapStatsEndpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api").RequireAuthorization().RequireHealthConsent();

        api.MapGet("/history", GetHistoryAsync)
            .WithTags("History")
            .WithName("GetHistory")
            .Produces<HistoryView>()
            .ProducesProblem(StatusCodes.Status400BadRequest);

        var stats = api.MapGroup("/stats").WithTags("Stats");
        stats.MapGet("/summary", GetSummaryAsync)
            .WithName("GetStatsSummary")
            .Produces<StatsSummaryView>()
            .ProducesProblem(StatusCodes.Status400BadRequest);
        stats.MapGet("/variability", GetVariabilityAsync)
            .WithName("GetStatsVariability")
            .Produces<VariabilityView>()
            .ProducesProblem(StatusCodes.Status400BadRequest);

        return app;
    }

    private static async Task<IResult> GetHistoryAsync(
        [FromQuery(Name = "from")] DateOnly start,
        [FromQuery(Name = "to")] DateOnly end,
        CurrentUser user,
        GetHistoryHandler handler,
        CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(new StatsRangeQuery(user.Id, start, end), cancellationToken);
        return result.IsFailure ? result.Error.ToProblem() : Results.Ok(result.Value);
    }

    private static async Task<IResult> GetSummaryAsync(
        [FromQuery(Name = "from")] DateOnly start,
        [FromQuery(Name = "to")] DateOnly end,
        CurrentUser user,
        GetStatsSummaryHandler handler,
        CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(new StatsRangeQuery(user.Id, start, end), cancellationToken);
        return result.IsFailure ? result.Error.ToProblem() : Results.Ok(result.Value);
    }

    private static async Task<IResult> GetVariabilityAsync(
        [FromQuery(Name = "from")] DateOnly start,
        [FromQuery(Name = "to")] DateOnly end,
        CurrentUser user,
        GetVariabilityHandler handler,
        CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(new StatsRangeQuery(user.Id, start, end), cancellationToken);
        return result.IsFailure ? result.Error.ToProblem() : Results.Ok(result.Value);
    }
}
