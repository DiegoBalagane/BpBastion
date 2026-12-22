using BpBastion.Domain.Common;

namespace BpBastion.Application.Identity;

/// <summary>Tokens handed to the caller after a login or a refresh. The refresh token is opaque and single-use.</summary>
public sealed record AuthSession(
    string AccessToken,
    DateTimeOffset AccessTokenExpiresAt,
    string RefreshToken,
    DateTimeOffset RefreshTokenExpiresAt);

public sealed record AccountProfile(string DisplayName, string Email, DateTimeOffset CreatedAt);

/// <summary>
/// Account lifecycle and credentials (NFR-SEC). Failures that could reveal whether an account exists
/// (unknown user, wrong password, locked account, reused or expired token) all surface as the same
/// <see cref="AccountErrors.InvalidCredentials"/> / <see cref="AccountErrors.InvalidRefreshToken"/>.
/// </summary>
public interface IAccountService
{
    /// <summary>
    /// Creates an account. An already registered e-mail yields the same success so that registration cannot be
    /// used to probe for accounts (ADR 0016).
    /// </summary>
    Task<Result> RegisterAsync(string email, string displayName, string password, CancellationToken cancellationToken);

    Task<Result<AuthSession>> LoginAsync(string email, string password, CancellationToken cancellationToken);

    /// <summary>Rotates the refresh token; a token that was already used revokes its whole family.</summary>
    Task<Result<AuthSession>> RefreshAsync(string refreshToken, CancellationToken cancellationToken);

    /// <summary>Revokes the token's family. Unknown tokens are ignored.</summary>
    Task LogoutAsync(string? refreshToken, CancellationToken cancellationToken);

    Task<Result<AccountProfile>> GetProfileAsync(UserId userId, CancellationToken cancellationToken);

    /// <summary>
    /// Changes the display name and, when it differs, the e-mail. An e-mail change needs the current password
    /// because the e-mail is the login name, and it ends every session but <paramref name="currentSessionId"/>
    /// (all of them when that is <c>null</c>). Must run inside an <c>ITransactionRunner</c> transaction.
    /// </summary>
    Task<Result> UpdateProfileAsync(
        UserId userId,
        string displayName,
        string email,
        string? currentPassword,
        Guid? currentSessionId,
        CancellationToken cancellationToken);

    /// <summary>Re-authentication for destructive actions. Wrong passwords count towards the lockout.</summary>
    Task<Result> ConfirmPasswordAsync(UserId userId, string password, CancellationToken cancellationToken);

    /// <summary>
    /// Whether an already signature-checked access token still maps to a live, unlocked account with the same
    /// security stamp. Makes account deletion and lockout effective before the token expires.
    /// </summary>
    Task<bool> IsAccessTokenSubjectValidAsync(UserId userId, string securityStamp, CancellationToken cancellationToken);

    /// <summary>Removes the account row, its role links and all refresh tokens.</summary>
    Task DeleteAccountAsync(UserId userId, CancellationToken cancellationToken);
}

/// <summary>Issues the short-lived JWT; implemented by the Api, which owns the signing key.</summary>
public interface IAccessTokenIssuer
{
    /// <param name="sessionId">The refresh-token family the access token belongs to.</param>
    (string Token, DateTimeOffset ExpiresAt) Issue(UserId userId, IReadOnlyCollection<string> roles, string securityStamp, Guid sessionId);
}
