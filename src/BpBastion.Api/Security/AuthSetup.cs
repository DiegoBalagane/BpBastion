using BpBastion.Application.Identity;
using BpBastion.Domain.Common;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.IdentityModel.Tokens;

namespace BpBastion.Api.Security;

internal static class AuthPolicies
{
    public const string Admin = "Admin";
    public const string AdminRole = BpBastion.Application.Identity.AccountRoles.Admin;
}

internal static class AuthSetup
{
    private const string Selector = "BpSelector";

    public static void AddBpAuthentication(this WebApplicationBuilder builder)
    {
        var isDevelopment = builder.Environment.IsDevelopment();
        var jwt = JwtOptions.Load(builder.Configuration, isDevelopment);
        builder.Services.AddSingleton(jwt);
        builder.Services.AddSingleton<BpBastion.Application.Identity.IAccessTokenIssuer, JwtTokenIssuer>();

        // DevAuth exists only in Development AND only with an explicit flag; anywhere else it is not even registered.
        var devUserId = Guid.Empty;
        var devAuthEnabled = isDevelopment && builder.Configuration.GetValue("DevAuth:Enabled", false);
        if (devAuthEnabled)
        {
            devUserId = builder.Configuration.GetValue<Guid>("DevAuth:UserId");
            if (devUserId == Guid.Empty)
            {
                throw new InvalidOperationException("DevAuth:UserId must be a non-empty GUID when DevAuth:Enabled is true.");
            }
        }

        var authentication = builder.Services.AddAuthentication(devAuthEnabled ? Selector : JwtBearerDefaults.AuthenticationScheme);
        authentication.AddJwtBearer(JwtBearerDefaults.AuthenticationScheme, bearer =>
        {
            bearer.MapInboundClaims = false;
            bearer.RequireHttpsMetadata = !isDevelopment;
            bearer.TokenValidationParameters = new TokenValidationParameters
            {
                ValidateIssuer = true,
                ValidIssuer = jwt.Issuer,
                ValidateAudience = true,
                ValidAudience = jwt.Audience,
                ValidateLifetime = true,
                RequireExpirationTime = true,
                ValidateIssuerSigningKey = true,
                IssuerSigningKey = new SymmetricSecurityKey(jwt.KeyBytes),
                ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
                ClockSkew = TimeSpan.FromSeconds(30),
                NameClaimType = "sub",
                RoleClaimType = JwtTokenIssuer.RoleClaim,
            };
            bearer.Events = new JwtBearerEvents
            {
                // Makes account deletion, lockout and e-mail change effective before the token expires.
                OnTokenValidated = async context =>
                {
                    var subject = context.Principal?.FindFirst("sub")?.Value;
                    var stamp = context.Principal?.FindFirst(JwtTokenIssuer.StampClaim)?.Value;
                    var accounts = context.HttpContext.RequestServices.GetRequiredService<IAccountService>();
                    var account = Guid.TryParse(subject, out var id) && stamp is not null
                        ? await accounts.FindAccessTokenSubjectAsync(new UserId(id), stamp, context.HttpContext.RequestAborted)
                        : null;
                    if (account is null)
                    {
                        context.Fail("The token no longer maps to a valid account.");
                    }
                    else if (account.HealthConsent)
                    {
                        context.Principal!.AddIdentity(HealthConsentGate.Identity());
                    }
                },
            };
        });

        if (devAuthEnabled)
        {
            authentication.AddScheme<DevAuthenticationOptions, DevAuthenticationHandler>(
                DevAuthenticationHandler.SchemeName,
                options => options.UserId = devUserId);
            authentication.AddPolicyScheme(Selector, Selector, options =>
                options.ForwardDefaultSelector = context =>
                    context.Request.Headers.Authorization.ToString().StartsWith(DevAuthenticationHandler.SchemeName, StringComparison.Ordinal)
                        ? DevAuthenticationHandler.SchemeName
                        : JwtBearerDefaults.AuthenticationScheme);
        }

        var authenticated = new AuthorizationPolicyBuilder()
            .RequireAuthenticatedUser()
            .RequireAssertion(context => CurrentUser.TryGetUserId(context.User, out _))
            .Build();
        builder.Services.AddAuthorizationBuilder()
            .SetDefaultPolicy(authenticated)
            .SetFallbackPolicy(authenticated)
            .AddPolicy(AuthPolicies.Admin, policy => policy
                .RequireAuthenticatedUser()
                .RequireRole(AuthPolicies.AdminRole)
                // The role is only issued to MFA sessions already; asked again so that neither check stands alone.
                .RequireClaim(JwtTokenIssuer.MethodClaim, JwtTokenIssuer.MfaMethod));
    }
}
