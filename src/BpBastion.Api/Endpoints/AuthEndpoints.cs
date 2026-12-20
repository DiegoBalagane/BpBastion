using BpBastion.Api.Http;
using BpBastion.Application.Identity;

namespace BpBastion.Api.Endpoints;

internal sealed record RegisterRequest(string Email, string DisplayName, string Password);

internal sealed record LoginRequest(string Email, string Password);

internal sealed record AccessTokenResponse(string AccessToken, DateTimeOffset ExpiresAt);

/// <summary>
/// Register, login, refresh, logout (ADR 0016). The refresh token travels only in an HttpOnly, Secure,
/// SameSite=Strict cookie scoped to /api/auth; refresh and logout also need the custom header, which a cross-site
/// form cannot send (and a cross-origin script cannot send without passing the CORS allow-list).
/// </summary>
internal static class AuthEndpoints
{
    public const string AuthRateLimitPolicy = "auth";
    public const string CookieName = "bp_refresh";
    public const string CookiePath = "/api/auth";
    public const string CsrfHeader = "X-BP-CSRF";

    public static IEndpointRouteBuilder MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        var auth = app.MapGroup(CookiePath)
            .AllowAnonymous()
            .RequireRateLimiting(AuthRateLimitPolicy)
            .WithTags("Auth");

        auth.MapPost("/register", RegisterAsync)
            .WithName("Register")
            .Produces(StatusCodes.Status202Accepted)
            .ProducesProblem(StatusCodes.Status400BadRequest);
        auth.MapPost("/login", LoginAsync)
            .WithName("Login")
            .Produces<AccessTokenResponse>()
            .ProducesProblem(StatusCodes.Status401Unauthorized);
        auth.MapPost("/refresh", RefreshAsync)
            .WithName("Refresh")
            .Produces<AccessTokenResponse>()
            .ProducesProblem(StatusCodes.Status401Unauthorized);
        auth.MapPost("/logout", LogoutAsync)
            .WithName("Logout")
            .Produces(StatusCodes.Status204NoContent);
        return app;
    }

    public static void ClearRefreshCookie(HttpResponse response) =>
        response.Cookies.Delete(CookieName, CookieOptions(null));

    private static CookieOptions CookieOptions(DateTimeOffset? expires) => new()
    {
        HttpOnly = true,
        Secure = true,
        SameSite = SameSiteMode.Strict,
        Path = CookiePath,
        IsEssential = true,
        Expires = expires,
    };

    private static async Task<IResult> RegisterAsync(RegisterRequest request, IAccountService accounts, CancellationToken ct)
    {
        var result = await accounts.RegisterAsync(request.Email, request.DisplayName, request.Password, ct);
        return result.IsFailure ? result.Error.ToProblem() : Results.Accepted();
    }

    private static async Task<IResult> LoginAsync(
        LoginRequest request,
        IAccountService accounts,
        HttpContext http,
        CancellationToken ct)
    {
        var result = await accounts.LoginAsync(request.Email, request.Password, ct);
        return result.IsFailure ? result.Error.ToProblem() : Issued(http, result.Value);
    }

    private static async Task<IResult> RefreshAsync(IAccountService accounts, HttpContext http, CancellationToken ct)
    {
        if (!HasCsrfHeader(http))
        {
            return CsrfProblem();
        }

        var result = await accounts.RefreshAsync(http.Request.Cookies[CookieName] ?? string.Empty, ct);
        if (result.IsFailure)
        {
            ClearRefreshCookie(http.Response);
            return result.Error.ToProblem();
        }

        return Issued(http, result.Value);
    }

    private static async Task<IResult> LogoutAsync(IAccountService accounts, HttpContext http, CancellationToken ct)
    {
        if (!HasCsrfHeader(http))
        {
            return CsrfProblem();
        }

        await accounts.LogoutAsync(http.Request.Cookies[CookieName], ct);
        ClearRefreshCookie(http.Response);
        return Results.NoContent();
    }

    private static IResult Issued(HttpContext http, AuthSession session)
    {
        http.Response.Cookies.Append(CookieName, session.RefreshToken, CookieOptions(session.RefreshTokenExpiresAt));
        return Results.Ok(new AccessTokenResponse(session.AccessToken, session.AccessTokenExpiresAt));
    }

    private static bool HasCsrfHeader(HttpContext http) => http.Request.Headers[CsrfHeader] == "1";

    private static IResult CsrfProblem() => Results.Problem(Problems.Create(
        StatusCodes.Status400BadRequest, "request.csrf_header_missing", $"The {CsrfHeader}: 1 header is required."));
}
