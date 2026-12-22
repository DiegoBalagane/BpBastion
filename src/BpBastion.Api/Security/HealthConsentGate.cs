using System.Security.Claims;
using BpBastion.Api.Http;

namespace BpBastion.Api.Security;

/// <summary>
/// Endpoints that read or write health data answer 403 <c>consent.required</c> while the caller has no consent in force
/// (ADR 0042). The claim is added by authentication from the database, never taken from the token.
/// </summary>
internal static class HealthConsentGate
{
    private const string ClaimType = "bp:health_consent";
    private const string ClaimValue = "true";

    public static Claim Claim() => new(ClaimType, ClaimValue);

    public static ClaimsIdentity Identity() => new([Claim()]);

    public static TBuilder RequireHealthConsent<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder =>
        builder.AddEndpointFilter<TBuilder>(async (context, next) =>
            context.HttpContext.User.HasClaim(ClaimType, ClaimValue)
                ? await next(context)
                : Results.Problem(Problems.Create(
                    StatusCodes.Status403Forbidden, "consent.required", "Consent to processing health data is required.")));
}
