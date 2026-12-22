using BpBastion.Api.Http;
using BpBastion.Api.Security;
using BpBastion.Application.Measurements;
using BpBastion.Domain.Measurements;

namespace BpBastion.Api.Endpoints;

internal sealed record RecordReadingRequest(
    DateOnly Date,
    Slot Slot,
    int Systolic,
    int Diastolic,
    int? Pulse = null,
    string? Note = null);

/// <summary>Full replacement of the reading's values: an omitted pulse or note clears it.</summary>
internal sealed record CorrectReadingRequest(
    int Systolic,
    int Diastolic,
    int? Pulse = null,
    string? Note = null);

internal static class MeasurementEndpoints
{
    public const string WriteRateLimitPolicy = "writes";

    public static IEndpointRouteBuilder MapMeasurementEndpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api").RequireAuthorization().RequireHealthConsent();

        var readings = api.MapGroup("/readings")
            .WithTags("Readings")
            .RequireRateLimiting(WriteRateLimitPolicy);
        readings.MapPost("/", RecordAsync)
            .WithName("RecordReading")
            .Produces<RecordedReading>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status409Conflict);
        readings.MapPut("/{id:guid}", CorrectAsync)
            .WithName("CorrectReading")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        readings.MapDelete("/{id:guid}", RemoveAsync)
            .WithName("RemoveReading")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        api.MapGet("/days/{date}", GetDayAsync)
            .WithTags("Days")
            .WithName("GetDay")
            .Produces<DayView>()
            .ProducesProblem(StatusCodes.Status400BadRequest);

        return app;
    }

    private static async Task<IResult> RecordAsync(
        RecordReadingRequest request,
        CurrentUser user,
        RecordReadingHandler handler,
        CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(
            new RecordReadingCommand(
                user.Id,
                request.Date,
                request.Slot,
                request.Systolic,
                request.Diastolic,
                request.Pulse,
                request.Note),
            cancellationToken);

        return result.IsFailure
            ? result.Error.ToProblem()
            : Results.Created($"/api/days/{result.Value.Date:yyyy-MM-dd}", result.Value);
    }

    private static async Task<IResult> CorrectAsync(
        Guid id,
        CorrectReadingRequest request,
        CurrentUser user,
        CorrectReadingHandler handler,
        CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(
            new CorrectReadingCommand(
                user.Id,
                new ReadingId(id),
                request.Systolic,
                request.Diastolic,
                request.Pulse,
                request.Note),
            cancellationToken);

        return result.IsFailure ? result.Error.ToProblem() : Results.NoContent();
    }

    private static async Task<IResult> RemoveAsync(
        Guid id,
        CurrentUser user,
        RemoveReadingHandler handler,
        CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(new RemoveReadingCommand(user.Id, new ReadingId(id)), cancellationToken);
        return result.IsFailure ? result.Error.ToProblem() : Results.NoContent();
    }

    private static async Task<IResult> GetDayAsync(
        DateOnly date,
        CurrentUser user,
        GetDayHandler handler,
        CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(new GetDayQuery(user.Id, date), cancellationToken);
        return result.IsFailure ? result.Error.ToProblem() : Results.Ok(result.Value);
    }
}
