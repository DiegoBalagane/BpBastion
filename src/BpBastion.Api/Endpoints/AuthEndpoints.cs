using BpBastion.Api.Http;
using BpBastion.Api.Security;
using BpBastion.Application.Identity;

namespace BpBastion.Api.Endpoints;

internal sealed record RegisterRequest(string Email, string DisplayName, string Password, string? HealthConsentVersion = null);

internal sealed record LoginRequest(string Email, string Password, string? MfaCode = null);

internal sealed record EmailRequest(string Email);

internal sealed record ConfirmEmailRequest(string Token, string Password);

internal sealed record ResetPasswordRequest(string Token, string Password);

internal sealed record AuthConfigResponse(bool RegistrationEnabled, bool DemoNotice);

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
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden);
        auth.MapPost("/confirm-email", ConfirmEmailAsync)
            .WithName("ConfirmEmail")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status409Conflict);
        auth.MapPost("/resend-confirmation", ResendConfirmationAsync)
            .WithName("ResendConfirmation")
            .Produces(StatusCodes.Status202Accepted);
        auth.MapPost("/forgot-password", ForgotPasswordAsync)
            .WithName("ForgotPassword")
            .Produces(StatusCodes.Status202Accepted);
        auth.MapPost("/reset-password", ResetPasswordAsync)
            .WithName("ResetPassword")
            .Produces(StatusCodes.Status204NoContent)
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

        // Outside the group: the login page asks on every visit, which must not use up the auth budget.
        app.MapGet(CookiePath + "/config", (RegistrationOptions registration, DemoOptions demo) =>
                Results.Ok(new AuthConfigResponse(registration.Enabled, demo.NoticeShown)))
            .AllowAnonymous()
            .WithTags("Auth")
            .WithName("GetAuthConfig")
            .Produces<AuthConfigResponse>();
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

    private static async Task<IResult> RegisterAsync(
        RegisterRequest request,
        IAccountService accounts,
        RegistrationOptions registration,
        CancellationToken ct)
    {
        if (!registration.Enabled)
        {
            return Results.Problem(Problems.Create(
                StatusCodes.Status403Forbidden, "auth.registration_disabled", "Registration is closed."));
        }

        var result = await accounts.RegisterAsync(request.Email, request.DisplayName, request.Password, request.HealthConsentVersion, ct);
        return result.IsFailure ? result.Error.ToProblem() : Results.Accepted();
    }

    private static async Task<IResult> ConfirmEmailAsync(ConfirmEmailRequest request, IAccountService accounts, CancellationToken ct)
    {
        var result = await accounts.ConfirmEmailAsync(request.Token, request.Password, ct);
        return result.IsFailure ? result.Error.ToProblem() : Results.NoContent();
    }

    private static async Task<IResult> ResendConfirmationAsync(EmailRequest request, IAccountService accounts, CancellationToken ct)
    {
        await accounts.RequestConfirmationAsync(request.Email, ct);
        return Results.Accepted();
    }

    private static async Task<IResult> ForgotPasswordAsync(EmailRequest request, IAccountService accounts, CancellationToken ct)
    {
        await accounts.RequestPasswordResetAsync(request.Email, ct);
        return Results.Accepted();
    }

    private static async Task<IResult> ResetPasswordAsync(ResetPasswordRequest request, IAccountService accounts, CancellationToken ct)
    {
        var result = await accounts.ResetPasswordAsync(request.Token, request.Password, ct);
        return result.IsFailure ? result.Error.ToProblem() : Results.NoContent();
    }

    private static async Task<IResult> LoginAsync(
        LoginRequest request,
        IAccountService accounts,
        HttpContext http,
        CancellationToken ct)
    {
        var result = await accounts.LoginAsync(request.Email, request.Password, request.MfaCode, ct);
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
