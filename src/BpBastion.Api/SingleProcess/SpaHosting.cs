namespace BpBastion.Api.SingleProcess;

/// <summary>The built web app served from <c>wwwroot</c> by the Api, in place of the nginx front door (ADR 0044).</summary>
internal static class SpaHosting
{
    /// <summary>Same policy as <c>web/nginx/security-headers.inc</c>.</summary>
    private const string ContentSecurityPolicy =
        "default-src 'none'; script-src 'self'; style-src 'self'; img-src 'self' data: blob:; font-src 'self'; "
        + "connect-src 'self'; manifest-src 'self'; base-uri 'none'; form-action 'self'; frame-ancestors 'none'";

    public static void UseSpaHeaders(this WebApplication app) =>
        app.Use((context, next) =>
        {
            var path = context.Request.Path;
            if (!path.StartsWithSegments("/api") && !path.StartsWithSegments("/health"))
            {
                context.Response.OnStarting(static state =>
                {
                    var http = (HttpContext)state;
                    var headers = http.Response.Headers;
                    headers["Content-Security-Policy"] = ContentSecurityPolicy;
                    headers.CacheControl = http.Request.Path.StartsWithSegments("/assets")
                        ? "public, max-age=31536000, immutable"
                        : "no-cache";
                    return Task.CompletedTask;
                }, context);
            }

            return next(context);
        });

    public static void UseSpaFiles(this WebApplication app)
    {
        app.UseDefaultFiles();
        app.UseStaticFiles();
    }

    public static void MapSpaFallback(this WebApplication app)
    {
        // An unknown API path stays a 404; every other path without an extension belongs to client-side routing.
        app.MapFallback("api/{**rest}", () => Results.NotFound()).AllowAnonymous();
        app.MapFallbackToFile("index.html").AllowAnonymous();
    }
}
