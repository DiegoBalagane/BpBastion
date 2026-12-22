using System.Text.Json;
using BpBastion.Api.Http;
using BpBastion.Api.Security;
using BpBastion.Application.Privacy;
using Microsoft.AspNetCore.Mvc;

namespace BpBastion.Api.Endpoints;

internal sealed record DeleteAccountRequest(string Password);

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
        return app;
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
