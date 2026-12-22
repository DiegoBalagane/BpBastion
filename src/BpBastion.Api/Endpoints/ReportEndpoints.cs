using BpBastion.Api.Http;
using BpBastion.Api.Security;
using BpBastion.Application.Reports;

namespace BpBastion.Api.Endpoints;

/// <summary>
/// Doctor report (spec 3.5, 5.4.B, 5.8). Generation is asynchronous: POST answers 202 with the id, the client polls
/// GET for the saga status. Always scoped to the authenticated user; a foreign id answers 404 (ADR 0009).
/// </summary>
internal static class ReportEndpoints
{
    public static IEndpointRouteBuilder MapReportEndpoints(this IEndpointRouteBuilder app)
    {
        var reports = app.MapGroup("/api/reports").RequireAuthorization().RequireHealthConsent().WithTags("Reports");

        reports.MapPost("/", RequestAsync)
            .RequireRateLimiting(MeasurementEndpoints.WriteRateLimitPolicy)
            .WithName("RequestReport")
            .Produces<ReportAcceptedResponse>(StatusCodes.Status202Accepted)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status409Conflict);

        reports.MapGet("/", ListAsync)
            .WithName("ListReports")
            .Produces<IReadOnlyList<ReportResponse>>();

        reports.MapGet("/{id:guid}", GetAsync)
            .WithName("GetReport")
            .Produces<ReportResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        reports.MapGet("/{id:guid}/download", DownloadAsync)
            .WithName("DownloadReport")
            .Produces(StatusCodes.Status200OK, contentType: "application/pdf")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        return app;
    }

    private static async Task<IResult> RequestAsync(
        RequestReportBody body,
        CurrentUser user,
        RequestReportHandler handler,
        CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(user.Id, body.ReportId, body.From, body.To, cancellationToken);
        if (result.IsFailure)
        {
            return result.Error.ToProblem();
        }

        // A repeated request with the same id and range answers exactly like the first one (idempotent retry).
        var location = $"/api/reports/{result.Value}";
        return Results.Accepted(location, new ReportAcceptedResponse(result.Value, location));
    }

    private static async Task<IResult> ListAsync(
        CurrentUser user,
        ListReportsHandler handler,
        CancellationToken cancellationToken)
    {
        var views = await handler.HandleAsync(user.Id, cancellationToken);
        return Results.Ok(views.Select(ReportResponse.Of).ToList());
    }

    private static async Task<IResult> GetAsync(
        Guid id,
        CurrentUser user,
        GetReportStatusHandler handler,
        CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(user.Id, id, cancellationToken);
        return result.IsFailure ? result.Error.ToProblem() : Results.Ok(ReportResponse.Of(result.Value));
    }

    /// <summary>
    /// Streams the PDF to its owner only. A foreign or unknown id answers 404 exactly like a missing one; a report that
    /// is not completed answers 409. The file name is built from the date range, never from user text.
    /// </summary>
    private static async Task<IResult> DownloadAsync(
        Guid id,
        HttpContext http,
        CurrentUser user,
        DownloadReportHandler handler,
        CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(user.Id, id, cancellationToken);
        if (result.IsFailure)
        {
            return result.Error.ToProblem();
        }

        // Health data: never cache, in any hop.
        http.Response.Headers.CacheControl = "private, no-store";
        return Results.File(result.Value.Content, SendReportEmailHandler.PdfContentType, result.Value.FileName);
    }
}

/// <summary>Request body of <c>POST /api/reports</c>. <c>reportId</c> is optional; send it to make retries idempotent.</summary>
internal sealed record RequestReportBody(DateOnly From, DateOnly To, Guid? ReportId = null);

internal sealed record ReportAcceptedResponse(Guid Id, string StatusUrl);

internal sealed record ReportResponse(
    Guid Id,
    ReportStatus Status,
    DateOnly From,
    DateOnly To,
    DateTimeOffset RequestedAtUtc,
    DateTimeOffset UpdatedAtUtc,
    DateTimeOffset? CompletedAtUtc,
    DateTimeOffset? FailedAtUtc,
    string? FailureCode,
    string? FailedStep,
    string? DownloadUrl)
{
    public static ReportResponse Of(ReportStatusView v) => new(
        v.Id,
        v.Status,
        v.From,
        v.To,
        v.RequestedAtUtc,
        v.UpdatedAtUtc,
        v.CompletedAtUtc,
        v.FailedAtUtc,
        v.FailureCode,
        v.FailedStep,
        v.Status == ReportStatus.Completed ? $"/api/reports/{v.Id}/download" : null);
}
