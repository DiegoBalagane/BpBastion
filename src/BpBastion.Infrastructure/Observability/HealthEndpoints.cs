using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace BpBastion.Infrastructure.Observability;

public static class HealthEndpoints
{
    /// <summary>The role that may see per-check details outside Development (the Api's <c>Admin</c> policy).</summary>
    private const string DetailsRole = "Admin";

    /// <summary>
    /// <c>/health/live</c>: the process answers, no dependency is touched. <c>/health/ready</c>: the checks tagged
    /// <see cref="HealthCheckRegistration.ReadyTag"/>. Both are anonymous (probes carry no token) and answer 200/503. The
    /// body is the bare status word; check names and descriptions are written only in Development or to an authenticated
    /// <c>Admin</c> (the Worker has no authentication, so only in Development).
    /// </summary>
    public static IEndpointRouteBuilder MapBpHealthEndpoints(this IEndpointRouteBuilder endpoints, bool isDevelopment)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        endpoints.MapHealthChecks("/health/live", new HealthCheckOptions
        {
            Predicate = _ => false,
            ResponseWriter = (context, report) => Write(context, report, isDevelopment),
        }).AllowAnonymous();

        endpoints.MapHealthChecks("/health/ready", new HealthCheckOptions
        {
            Predicate = check => check.Tags.Contains(HealthCheckRegistration.ReadyTag),
            ResponseWriter = (context, report) => Write(context, report, isDevelopment),
        }).AllowAnonymous();

        return endpoints;
    }

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static Task Write(HttpContext context, HealthReport report, bool isDevelopment)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (!isDevelopment && !context.User.IsInRole(DetailsRole))
        {
            context.Response.ContentType = "text/plain; charset=utf-8";
            return context.Response.WriteAsync(report.Status.ToString(), context.RequestAborted);
        }

        context.Response.ContentType = "application/json; charset=utf-8";
        var body = new
        {
            status = report.Status.ToString(),
            totalDurationMs = (long)report.TotalDuration.TotalMilliseconds,
            checks = report.Entries.Select(e => new
            {
                name = e.Key,
                status = e.Value.Status.ToString(),
                durationMs = (long)e.Value.Duration.TotalMilliseconds,
                description = e.Value.Description,
            }),
        };
        return context.Response.WriteAsync(JsonSerializer.Serialize(body, Json), context.RequestAborted);
    }
}
