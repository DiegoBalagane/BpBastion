using System.Text.Json;
using BpBastion.Api.Http;
using BpBastion.Api.Security;
using BpBastion.Application.Privacy;
using Microsoft.AspNetCore.Mvc;

namespace BpBastion.Api.Endpoints;

internal sealed record DeleteAccountRequest(string Password);

internal sealed record GrantConsentRequest(string Version);

/// <summary>US-8 (RODO): export and erasure of the caller's own data. Both act only on the authenticated user.</summary>
internal static class MeEndpoints
{
    public static IEndpointRouteBuilder MapMeEndpoints(this IEndpointRouteBuilder app)
    {
        var me = app.MapGroup("/api/me").RequireAuthorization().WithTags("Privacy");
        me.MapGet("/export", ExportAsync)
            .RequireRateLimiting(ApiHardening.ExportRateLimitPolicy)
            .WithName("ExportMyData")
            .Produces(StatusCodes.Status200OK, contentType: "application/json");
        me.MapDelete("/", DeleteAsync)
            .RequireRateLimiting(AuthEndpoints.AuthRateLimitPolicy)
            .WithName("DeleteMyAccount")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status401Unauthorized);

        // Open without consent: this is where it is given.
        me.MapGet("/consent", async (CurrentUser user, IHealthConsentService consent, CancellationToken ct) =>
                Results.Ok(await consent.GetAsync(user.Id, ct)))
            .WithName("GetHealthConsent")
            .Produces<HealthConsentStatus>();
        me.MapPost("/consent", GrantConsentAsync)
            .WithName("GrantHealthConsent")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status400BadRequest);
        me.MapDelete("/consent", async (CurrentUser user, IHealthConsentService consent, CancellationToken ct) =>
            {
                await consent.WithdrawAsync(user.Id, ct);
                return Results.NoContent();
            })
            .WithName("WithdrawHealthConsent")
            .Produces(StatusCodes.Status204NoContent);
        return app;
    }

    private static async Task<IResult> GrantConsentAsync(
        GrantConsentRequest request,
        CurrentUser user,
        IHealthConsentService consent,
        CancellationToken ct)
    {
        var result = await consent.GrantAsync(user.Id, request.Version, ct);
        return result.IsFailure ? result.Error.ToProblem() : Results.NoContent();
    }

    private static async Task ExportAsync(CurrentUser user, IUserDataExporter exporter, HttpContext http, CancellationToken ct)
    {
        http.Response.ContentType = "application/json; charset=utf-8";
        http.Response.Headers.ContentDisposition = "attachment; filename=\"bp-bastion-export.json\"";
        await using var writer = new Utf8JsonWriter(http.Response.Body);
        await exporter.WriteAsync(user.Id, writer, ct);
    }

    private static async Task<IResult> DeleteAsync(
        [FromBody] DeleteAccountRequest request,
        CurrentUser user,
        DeleteAccountHandler handler,
        HttpContext http,
        CancellationToken ct)
    {
        var result = await handler.HandleAsync(user.Id, request.Password, ct);
        if (result.IsFailure)
        {
            return result.Error.ToProblem();
        }

        AuthEndpoints.ClearRefreshCookie(http.Response);
        return Results.NoContent();
    }
}
