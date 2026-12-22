using BpBastion.Api.Http;
using BpBastion.Api.Security;
using BpBastion.Application.Identity;

namespace BpBastion.Api.Endpoints;

internal sealed record MfaSetupRequest(string Password);

internal sealed record MfaCodeRequest(string Code);

internal sealed record MfaDisableRequest(string Password, string Code);

internal sealed record RecoveryCodesResponse(IReadOnlyList<string> RecoveryCodes);

/// <summary>Two-step verification of the caller's own account (ADR 0040). Rate limited like the auth routes.</summary>
internal static class MfaEndpoints
{
    public static IEndpointRouteBuilder MapMfaEndpoints(this IEndpointRouteBuilder app)
    {
        var mfa = app.MapGroup("/api/me/mfa").RequireAuthorization().WithTags("Mfa");
        mfa.MapGet("/", StatusAsync)
            .WithName("GetMfaStatus")
            .Produces<MfaStatus>();
        mfa.MapPost("/setup", SetupAsync)
            .RequireRateLimiting(AuthEndpoints.AuthRateLimitPolicy)
            .WithName("SetupMfa")
            .Produces<MfaSetup>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status409Conflict);
        mfa.MapPost("/enable", EnableAsync)
            .RequireRateLimiting(AuthEndpoints.AuthRateLimitPolicy)
            .WithName("EnableMfa")
            .Produces<RecoveryCodesResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status409Conflict);
        mfa.MapPost("/disable", DisableAsync)
            .RequireRateLimiting(AuthEndpoints.AuthRateLimitPolicy)
            .WithName("DisableMfa")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status409Conflict);
        mfa.MapPost("/recovery-codes", RegenerateAsync)
            .RequireRateLimiting(AuthEndpoints.AuthRateLimitPolicy)
            .WithName("RegenerateRecoveryCodes")
            .Produces<RecoveryCodesResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status409Conflict);
        return app;
    }

    /// <summary>DevAuth has no session claim.</summary>
    private static Guid? SessionOf(HttpContext http) =>
        Guid.TryParse(http.User.FindFirst(JwtTokenIssuer.SessionClaim)?.Value, out var sid) ? sid : null;

    private static async Task<IResult> StatusAsync(CurrentUser user, IMfaService service, HttpContext http, CancellationToken ct)
    {
        var result = await service.GetStatusAsync(user.Id, SessionOf(http), ct);
        return result.IsFailure ? result.Error.ToProblem() : Results.Ok(result.Value);
    }

    private static async Task<IResult> SetupAsync(MfaSetupRequest request, CurrentUser user, IMfaService service, CancellationToken ct)
    {
        var result = await service.SetupAsync(user.Id, request.Password, ct);
        return result.IsFailure ? result.Error.ToProblem() : Results.Ok(result.Value);
    }

    private static async Task<IResult> EnableAsync(
        MfaCodeRequest request,
        CurrentUser user,
        IMfaService service,
        HttpContext http,
        CancellationToken ct)
    {
        var result = await service.EnableAsync(user.Id, request.Code, SessionOf(http), ct);
        return result.IsFailure ? result.Error.ToProblem() : Results.Ok(new RecoveryCodesResponse(result.Value));
    }

    private static async Task<IResult> DisableAsync(
        MfaDisableRequest request,
        CurrentUser user,
        IMfaService service,
        HttpContext http,
        CancellationToken ct)
    {
        var result = await service.DisableAsync(user.Id, request.Password, request.Code, SessionOf(http), ct);
        return result.IsFailure ? result.Error.ToProblem() : Results.NoContent();
    }

    private static async Task<IResult> RegenerateAsync(MfaCodeRequest request, CurrentUser user, IMfaService service, CancellationToken ct)
    {
        var result = await service.RegenerateRecoveryCodesAsync(user.Id, request.Code, ct);
        return result.IsFailure ? result.Error.ToProblem() : Results.Ok(new RecoveryCodesResponse(result.Value));
    }
}
