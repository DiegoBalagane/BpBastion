using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace BpBastion.Api.Security;

internal sealed class DevAuthenticationOptions : AuthenticationSchemeOptions
{
    public Guid UserId { get; set; }
}

/// <summary>
/// Development-only scheme (S03; since S10a only behind DevAuth:Enabled, next to the real JWT scheme). A request that sends <c>Authorization: DevAuth</c>
/// becomes the single fixed test user from configuration; anything else stays anonymous (401).
/// The identity never comes from the request, so there is nothing to spoof.
/// </summary>
internal sealed class DevAuthenticationHandler(
    IOptionsMonitor<DevAuthenticationOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder) : AuthenticationHandler<DevAuthenticationOptions>(options, logger, encoder)
{
    public const string SchemeName = "DevAuth";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!AuthenticationHeaderValue.TryParse(Request.Headers.Authorization, out var header)
            || !string.Equals(header.Scheme, SchemeName, StringComparison.Ordinal))
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        var identity = new ClaimsIdentity(
            [new Claim(ClaimTypes.NameIdentifier, Options.UserId.ToString())],
            SchemeName);
        // The fixed test user has no account that could give consent; the scheme exists in Development only.
        identity.AddClaim(HealthConsentGate.Claim());
        var ticket = new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName);
        return Task.FromResult(AuthenticateResult.Success(ticket));
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        Response.Headers.WWWAuthenticate = SchemeName;
        return base.HandleChallengeAsync(properties);
    }
}
