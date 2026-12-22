using System.Globalization;
using System.Threading.RateLimiting;
using BpBastion.Api.Endpoints;
using BpBastion.Api.Http;
using Microsoft.AspNetCore.RateLimiting;

namespace BpBastion.Api.Security;

/// <summary>Transport and abuse protections (NFR-SEC); all limits are configuration-driven with safe defaults.</summary>
internal static class ApiHardening
{
    public const string CorsPolicy = "web";

    public const string ExportRateLimitPolicy = "export";

    /// <summary>Payloads are tiny (a note is capped at 500 characters); 16 KiB leaves headroom.</summary>
    public const long MaxRequestBodyBytes = 16 * 1024;

    public static WebApplicationBuilder AddApiHardening(this WebApplicationBuilder builder)
    {
        builder.WebHost.ConfigureKestrel(options =>
        {
            options.AddServerHeader = false;
            options.Limits.MaxRequestBodySize = MaxRequestBodyBytes;
        });

        builder.Services.AddHsts(options =>
        {
            options.MaxAge = TimeSpan.FromDays(365);
            options.IncludeSubDomains = true;
        });

        var origins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
        foreach (var origin in origins)
        {
            if (!Uri.TryCreate(origin, UriKind.Absolute, out var uri)
                || uri.Scheme is not ("http" or "https")
                || uri.PathAndQuery != "/")
            {
                throw new InvalidOperationException(
                    "Cors:AllowedOrigins must contain exact origins such as https://app.example.com (no wildcard, no path).");
            }
        }

        // No configured origin = no cross-origin access at all. Credentials (the refresh cookie) are allowed only for the explicit origins.
        builder.Services.AddCors(options => options.AddPolicy(CorsPolicy, policy => policy
            .WithOrigins(origins)
            .WithMethods("GET", "POST", "PUT", "DELETE")
            .WithHeaders("Content-Type", "Authorization", AuthEndpoints.CsrfHeader)
            .AllowCredentials()
            .SetPreflightMaxAge(TimeSpan.FromMinutes(10))));

        var permitLimit = builder.Configuration.GetValue("RateLimiting:Writes:PermitLimit", 30);
        var window = TimeSpan.FromSeconds(builder.Configuration.GetValue("RateLimiting:Writes:WindowSeconds", 60));
        builder.Services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            // Every signed-in GET counts, so a new read endpoint is covered without an annotation (ADR 0037).
            var readPermits = builder.Configuration.GetValue("RateLimiting:Reads:PermitLimit", 300);
            var readWindow = TimeSpan.FromSeconds(builder.Configuration.GetValue("RateLimiting:Reads:WindowSeconds", 60));
            options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(httpContext =>
                HttpMethods.IsGet(httpContext.Request.Method) && CurrentUser.TryGetUserId(httpContext.User, out var userId)
                    ? RateLimitPartition.GetFixedWindowLimiter(
                        "reads-user:" + userId,
                        _ => new FixedWindowRateLimiterOptions { PermitLimit = readPermits, Window = readWindow, QueueLimit = 0 })
                    : RateLimitPartition.GetNoLimiter("unlimited"));
            // The export reads everything the user has, so it gets a much smaller budget of its own.
            var exportPermits = builder.Configuration.GetValue("RateLimiting:Export:PermitLimit", 5);
            var exportWindow = TimeSpan.FromSeconds(builder.Configuration.GetValue("RateLimiting:Export:WindowSeconds", 600));
            options.AddPolicy(ExportRateLimitPolicy, httpContext =>
            {
                var key = CurrentUser.TryGetUserId(httpContext.User, out var userId)
                    ? "export-user:" + userId
                    : "export-ip:" + httpContext.Connection.RemoteIpAddress;
                return RateLimitPartition.GetFixedWindowLimiter(
                    key,
                    _ => new FixedWindowRateLimiterOptions { PermitLimit = exportPermits, Window = exportWindow, QueueLimit = 0 });
            });
            options.AddPolicy(MeasurementEndpoints.WriteRateLimitPolicy, httpContext =>
            {
                // Per user once authenticated, otherwise per client address.
                var key = CurrentUser.TryGetUserId(httpContext.User, out var userId)
                    ? "user:" + userId
                    : "ip:" + httpContext.Connection.RemoteIpAddress;
                return RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = permitLimit,
                    Window = window,
                    QueueLimit = 0,
                });
            });
            var authPermits = builder.Configuration.GetValue("RateLimiting:Auth:PermitLimit", 10);
            var authWindow = TimeSpan.FromSeconds(builder.Configuration.GetValue("RateLimiting:Auth:WindowSeconds", 60));
            options.AddPolicy(AuthEndpoints.AuthRateLimitPolicy, httpContext => RateLimitPartition.GetFixedWindowLimiter(
                "auth-ip:" + httpContext.Connection.RemoteIpAddress,
                _ => new FixedWindowRateLimiterOptions { PermitLimit = authPermits, Window = authWindow, QueueLimit = 0 }));
            // Admin replay moves broker messages: few calls per admin, however many requests an attacker with a stolen token sends.
            var replayPermits = builder.Configuration.GetValue("RateLimiting:AdminReplay:PermitLimit", 5);
            var replayWindow = TimeSpan.FromSeconds(builder.Configuration.GetValue("RateLimiting:AdminReplay:WindowSeconds", 60));
            options.AddPolicy(AdminMessagingEndpoints.ReplayRateLimitPolicy, httpContext =>
            {
                var key = CurrentUser.TryGetUserId(httpContext.User, out var userId)
                    ? "admin-replay-user:" + userId
                    : "admin-replay-ip:" + httpContext.Connection.RemoteIpAddress;
                return RateLimitPartition.GetFixedWindowLimiter(
                    key,
                    _ => new FixedWindowRateLimiterOptions { PermitLimit = replayPermits, Window = replayWindow, QueueLimit = 0 });
            });
            // On-demand ML analysis is CPU work in the Worker: a few runs per user per window, however fast they click.
            var analysisPermits = builder.Configuration.GetValue("RateLimiting:AnalysisRun:PermitLimit", 3);
            var analysisWindow = TimeSpan.FromSeconds(builder.Configuration.GetValue("RateLimiting:AnalysisRun:WindowSeconds", 600));
            options.AddPolicy(AnalysisEndpoints.RunRateLimitPolicy, httpContext =>
            {
                var key = CurrentUser.TryGetUserId(httpContext.User, out var userId)
                    ? "analysis-run-user:" + userId
                    : "analysis-run-ip:" + httpContext.Connection.RemoteIpAddress;
                return RateLimitPartition.GetFixedWindowLimiter(
                    key,
                    _ => new FixedWindowRateLimiterOptions { PermitLimit = analysisPermits, Window = analysisWindow, QueueLimit = 0 });
            });
            options.OnRejected = async (context, cancellationToken) =>
            {
                if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                {
                    context.HttpContext.Response.Headers.RetryAfter =
                        ((int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
                }

                var problem = Problems.Create(
                    StatusCodes.Status429TooManyRequests,
                    ProblemCodes.RateLimited,
                    "Too many requests. Try again later.");
                context.HttpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;
                var service = context.HttpContext.RequestServices.GetRequiredService<IProblemDetailsService>();
                await service.WriteAsync(new ProblemDetailsContext { HttpContext = context.HttpContext, ProblemDetails = problem });
            };
        });

        return builder;
    }

    /// <summary>
    /// Headers on every response, set in <c>OnStarting</c> because the exception handler clears the response.
    /// <c>private, no-store</c> keeps health data out of shared caches and out of any cache that outlives the request.
    /// </summary>
    public static IApplicationBuilder UseSecurityHeaders(this IApplicationBuilder app) =>
        app.Use((context, next) =>
        {
            context.Response.OnStarting(static state =>
            {
                var headers = ((HttpContext)state).Response.Headers;
                headers.XContentTypeOptions = "nosniff";
                headers["Referrer-Policy"] = "no-referrer";
                headers["Content-Security-Policy"] = "default-src 'none'; frame-ancestors 'none'";
                headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=()";
                headers.CacheControl = "private, no-store";
                return Task.CompletedTask;
            }, context);
            return next(context);
        });
}
