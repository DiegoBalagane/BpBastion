using BpBastion.Api.Endpoints;
using BpBastion.Api.Http;
using BpBastion.Api.Security;
using BpBastion.Domain.Common;
using BpBastion.SeedGenerator;

namespace BpBastion.Api.Dev;

/// <summary>Registered only when the environment is Development (see Program.cs); absent routes answer 404.</summary>
internal static class DevEndpoints
{
    public static readonly Error UnknownScenario = Error.Validation(
        "dev_seed.unknown_scenario",
        $"The scenario must be one of: {string.Join(", ", SeedScenarioNames.All)}.");

    public static readonly Error UserMismatch = Error.Conflict(
        "dev_seed.user_mismatch",
        "The 'user' parameter does not match the user this API instance runs as.");

    /// <summary>
    /// Outside Development the seed endpoint does not exist. The global fallback policy would answer an unknown route
    /// with 401, which hints that something is there, so every /api/dev/* request gets an anonymous plain 404 instead.
    /// </summary>
    public static IEndpointRouteBuilder MapDevEndpointsAbsent(this IEndpointRouteBuilder app)
    {
        app.Map("/api/dev/{**path}", () => Results.StatusCode(StatusCodes.Status404NotFound)).AllowAnonymous();
        return app;
    }

    public static IEndpointRouteBuilder MapDevEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/dev/seed", SeedAsync)
            .RequireAuthorization()
            .RequireRateLimiting(MeasurementEndpoints.WriteRateLimitPolicy)
            .WithTags("Dev")
            .WithName("DevSeed")
            .Produces<DevSeedResult>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status409Conflict);

        return app;
    }

    private static async Task<IResult> SeedAsync(
        string? scenario,
        Guid? user,
        CurrentUser current,
        DevSeedService service,
        CancellationToken cancellationToken)
    {
        if (!SeedScenarioNames.TryParse(scenario, out var parsed))
        {
            return UnknownScenario.ToProblem();
        }

        // Optional guard for the CLI: refuse to wipe someone else's data when --user names a different account.
        if (user is { } expected && expected != current.Id.Value)
        {
            return UserMismatch.ToProblem();
        }

        return Results.Ok(await service.ReplaceAsync(current.Id, parsed, cancellationToken));
    }
}
