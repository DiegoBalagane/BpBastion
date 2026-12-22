using BpBastion.Api.Http;
using BpBastion.Api.Security;
using BpBastion.Application.Analysis;
using BpBastion.Domain.Analysis;

namespace BpBastion.Api.Endpoints;

/// <summary>
/// US-4: the alert list and acknowledgement (spec 5.8). Always scoped to the authenticated user; an id that
/// belongs to someone else answers 404 exactly like a missing one (ADR 0009).
/// </summary>
internal static class AlertEndpoints
{
    public static IEndpointRouteBuilder MapAlertEndpoints(this IEndpointRouteBuilder app)
    {
        var alerts = app.MapGroup("/api/alerts").RequireAuthorization().RequireHealthConsent().WithTags("Alerts");

        alerts.MapGet("/", ListAsync)
            .WithName("ListAlerts")
            .Produces<IReadOnlyList<AlertView>>()
            .ProducesProblem(StatusCodes.Status400BadRequest);

        alerts.MapPost("/{id:guid}/acknowledge", AcknowledgeAsync)
            .RequireRateLimiting(MeasurementEndpoints.WriteRateLimitPolicy)
            .WithName("AcknowledgeAlert")
            .Produces<AlertView>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        return app;
    }

    private static async Task<IResult> ListAsync(
        string? status,
        CurrentUser user,
        ListAlertsHandler handler,
        CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(user.Id, status, cancellationToken);
        return result.IsFailure ? result.Error.ToProblem() : Results.Ok(result.Value);
    }

    private static async Task<IResult> AcknowledgeAsync(
        Guid id,
        CurrentUser user,
        AcknowledgeAlertHandler handler,
        CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(user.Id, new AlertId(id), cancellationToken);
        return result.IsFailure ? result.Error.ToProblem() : Results.Ok(result.Value);
    }
}
