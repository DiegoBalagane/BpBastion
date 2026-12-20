using BpBastion.Api.Http;
using BpBastion.Api.Security;
using BpBastion.Application.Messaging;

namespace BpBastion.Api.Endpoints;

/// <summary>
/// Spec 5.5 poison-message replay: <c>POST /api/admin/queues/{queue}/replay</c> moves messages from
/// <c>{queue}_error</c> back to <c>{queue}</c>. Admin role only, rate limited, every call audited by id (ADR 0021).
/// </summary>
internal static partial class AdminMessagingEndpoints
{
    public const string ReplayRateLimitPolicy = "admin-replay";

    public static IEndpointRouteBuilder MapAdminMessagingEndpoints(this IEndpointRouteBuilder app)
    {
        var admin = app.MapGroup("/api/admin").RequireAuthorization(AuthPolicies.Admin).WithTags("Admin");
        admin.MapPost("/queues/{queue}/replay", ReplayAsync)
            .RequireRateLimiting(ReplayRateLimitPolicy)
            .WithName("ReplayDeadLetters")
            .Produces<DeadLetterReplayResult>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);
        return app;
    }

    private static async Task<IResult> ReplayAsync(
        string queue,
        int? max,
        CurrentUser user,
        IDeadLetterReplayer replayer,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        var logger = loggerFactory.CreateLogger("BpBastion.Audit.DeadLetterReplay");
        var requested = max ?? DeadLetterErrors.DefaultMaxMessages;
        try
        {
            var result = await replayer.ReplayAsync(queue, requested, cancellationToken);
            if (result.IsFailure)
            {
                LogRejected(logger, user.Id.Value, result.Error.Code);
                return result.Error.ToProblem();
            }

            var replay = result.Value;
            LogReplayed(logger, user.Id.Value, replay.Queue, replay.Moved, replay.Remaining, replay.MessageIds);
            return Results.Ok(replay);
        }
        catch (MessageBrokerUnavailableException)
        {
            LogRejected(logger, user.Id.Value, "messaging.broker_unavailable");
            return Results.Problem(Problems.Create(
                StatusCodes.Status503ServiceUnavailable,
                "messaging.broker_unavailable",
                "The message broker is unavailable."));
        }
    }

    // Audit trail (NFR-SEC): who, which queue, how many, which message ids. Never message content.
    [LoggerMessage(
        EventId = 5001,
        Level = LogLevel.Warning,
        Message = "Dead-letter replay by admin {AdminUserId}: queue {Queue}, moved {Moved}, remaining {Remaining}, message ids {MessageIds}.")]
    private static partial void LogReplayed(
        ILogger logger, Guid adminUserId, string queue, int moved, long remaining, IReadOnlyList<Guid> messageIds);

    [LoggerMessage(
        EventId = 5002,
        Level = LogLevel.Warning,
        Message = "Dead-letter replay by admin {AdminUserId} rejected: {Code}.")]
    private static partial void LogRejected(ILogger logger, Guid adminUserId, string code);
}
