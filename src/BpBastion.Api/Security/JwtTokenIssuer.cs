using BpBastion.Application.Identity;
using BpBastion.Domain.Common;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using System.Security.Claims;

namespace BpBastion.Api.Security;

/// <summary>Signs short-lived HS256 access tokens. Claims: sub, jti, stamp (security stamp), sid (session), role.</summary>
internal sealed class JwtTokenIssuer(JwtOptions options, TimeProvider clock) : IAccessTokenIssuer
{
    public const string StampClaim = "stamp";
    public const string SessionClaim = "sid";
    public const string RoleClaim = "role";

    private readonly SymmetricSecurityKey _key = new(options.KeyBytes);

    public (string Token, DateTimeOffset ExpiresAt) Issue(UserId userId, IReadOnlyCollection<string> roles, string securityStamp, Guid sessionId)
    {
        var now = clock.GetUtcNow();
        var expires = now.AddMinutes(options.AccessTokenMinutes);
        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, userId.ToString()),
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N")),
            new(StampClaim, securityStamp),
            new(SessionClaim, sessionId.ToString()),
        };
        claims.AddRange(roles.Select(r => new Claim(RoleClaim, r)));

        var descriptor = new SecurityTokenDescriptor
        {
            Subject = new ClaimsIdentity(claims),
            Issuer = options.Issuer,
            Audience = options.Audience,
            IssuedAt = now.UtcDateTime,
            NotBefore = now.UtcDateTime,
            Expires = expires.UtcDateTime,
            SigningCredentials = new SigningCredentials(_key, SecurityAlgorithms.HmacSha256),
        };
        return (new JsonWebTokenHandler().CreateToken(descriptor), expires);
    }
}
