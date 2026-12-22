using BpBastion.Api.Http;
using BpBastion.Api.Security;
using BpBastion.Application.Settings;

namespace BpBastion.Api.Endpoints;

internal sealed record UpdateSettingsRequest(
    string TimeZoneId,
    TimeOnly MorningSlotTime,
    TimeOnly EveningSlotTime,
    int GraceMinutes,
    ThresholdsDto Thresholds,
    bool ReminderOptOut,
    string DisplayName,
    string Email,
    string? CurrentPassword = null);

/// <summary>US-7: GET/PUT /api/settings (spec 5.8). A PUT replaces everything; an e-mail change needs the current password.</summary>
internal static class SettingsEndpoints
{
    public static IEndpointRouteBuilder MapSettingsEndpoints(this IEndpointRouteBuilder app)
    {
        var settings = app.MapGroup("/api/settings").RequireAuthorization().WithTags("Settings");
        settings.MapGet("/", GetAsync)
            .WithName("GetSettings")
            .Produces<SettingsView>();
        settings.MapPut("/", PutAsync)
            .RequireRateLimiting(MeasurementEndpoints.WriteRateLimitPolicy)
            .WithName("UpdateSettings")
            .Produces<SettingsView>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status409Conflict);
        return app;
    }

    private static async Task<IResult> GetAsync(CurrentUser user, GetSettingsHandler handler, CancellationToken ct)
    {
        var result = await handler.HandleAsync(user.Id, ct);
        return result.IsFailure ? result.Error.ToProblem() : Results.Ok(result.Value);
    }

    private static async Task<IResult> PutAsync(
        UpdateSettingsRequest request,
        CurrentUser user,
        UpdateSettingsHandler handler,
        HttpContext http,
        CancellationToken ct)
    {
        // The session that asks for an e-mail change survives it; DevAuth has no session claim.
        Guid? sessionId = Guid.TryParse(http.User.FindFirst(JwtTokenIssuer.SessionClaim)?.Value, out var sid) ? sid : null;
        var result = await handler.HandleAsync(
            new UpdateSettingsCommand(
                user.Id,
                request.TimeZoneId,
                request.MorningSlotTime,
                request.EveningSlotTime,
                request.GraceMinutes,
                request.Thresholds,
                request.ReminderOptOut,
                request.DisplayName,
                request.Email,
                request.CurrentPassword,
                sessionId),
            ct);
        return result.IsFailure ? result.Error.ToProblem() : Results.Ok(result.Value);
    }
}
