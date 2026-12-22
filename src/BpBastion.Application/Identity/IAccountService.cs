using BpBastion.Domain.Common;

namespace BpBastion.Application.Identity;

/// <summary>Tokens handed to the caller after a login or a refresh. The refresh token is opaque and single-use.</summary>
public sealed record AuthSession(
    string AccessToken,
    DateTimeOffset AccessTokenExpiresAt,
    string RefreshToken,
    DateTimeOffset RefreshTokenExpiresAt);

/// <param name="HealthConsent">The current consent to processing health data is in force (ADR 0043).</param>
public sealed record AccessSubject(bool HealthConsent);

/// <param name="PendingEmail">A new address waiting for its confirmation link, if any.</param>
public sealed record AccountProfile(string DisplayName, string Email, DateTimeOffset CreatedAt, string? PendingEmail = null);

/// <summary>
/// Account lifecycle and credentials (NFR-SEC). Failures that could reveal whether an account exists
/// (unknown user, wrong password, locked account, reused or expired token) all surface as the same
/// <see cref="AccountErrors.InvalidCredentials"/> / <see cref="AccountErrors.InvalidRefreshToken"/>.
/// </summary>
public interface IAccountService
{
    /// <summary>
    /// Creates an unconfirmed account and e-mails a confirmation link. An already registered e-mail yields the same
    /// success so that registration cannot be used to probe for accounts (ADR 0016, ADR 0040).
    /// </summary>
    /// <param name="healthConsentVersion">
    /// Version of the consent to processing health data the person ticked (ADR 0043); without the current one no
    /// account is created.
    /// </param>
    Task<Result> RegisterAsync(
        string email,
        string displayName,
        string password,
        string? healthConsentVersion,
        CancellationToken cancellationToken);

    /// <summary>
    /// Confirms a new account or a new address. Needs the password too, so that whoever typed somebody else's
    /// address does not get a usable account when the owner of the mailbox clicks the link.
    /// </summary>
    Task<Result> ConfirmEmailAsync(string token, string password, CancellationToken cancellationToken);

    /// <summary>Sends another confirmation link. Silent when there is no unconfirmed account or the hourly cap is hit.</summary>
    Task RequestConfirmationAsync(string email, CancellationToken cancellationToken);

    /// <summary>Sends a reset link. Silent when there is no account or the hourly cap is hit.</summary>
    Task RequestPasswordResetAsync(string email, CancellationToken cancellationToken);

    /// <summary>Sets a new password from a reset link, confirms the address, lifts a lockout and ends every session.</summary>
    Task<Result> ResetPasswordAsync(string token, string password, CancellationToken cancellationToken);

    /// <param name="mfaCode">TOTP or recovery code, needed when two-step verification is on.</param>
    Task<Result<AuthSession>> LoginAsync(string email, string password, string? mfaCode, CancellationToken cancellationToken);

    /// <summary>Rotates the refresh token; a token that was already used revokes its whole family.</summary>
    Task<Result<AuthSession>> RefreshAsync(string refreshToken, CancellationToken cancellationToken);

    /// <summary>Revokes the token's family. Unknown tokens are ignored.</summary>
    Task LogoutAsync(string? refreshToken, CancellationToken cancellationToken);

    Task<Result<AccountProfile>> GetProfileAsync(UserId userId, CancellationToken cancellationToken);

    /// <summary>
    /// Changes the display name and, when it differs, starts an e-mail change: the current password is needed, a
    /// confirmation link goes to the new address and the old one stays until it is used. An address that belongs to
    /// somebody else gives the same success and no e-mail. Must run inside an <c>ITransactionRunner</c> transaction.
    /// </summary>
    Task<Result> UpdateProfileAsync(
        UserId userId,
        string displayName,
        string email,
        string? currentPassword,
        CancellationToken cancellationToken);

    /// <summary>Re-authentication for destructive actions. Wrong passwords count towards the lockout.</summary>
    Task<Result> ConfirmPasswordAsync(UserId userId, string password, CancellationToken cancellationToken);

    /// <summary>
    /// Whether an already signature-checked access token still maps to a live, unlocked account with the same
    /// security stamp. Makes account deletion and lockout effective before the token expires.
    /// </summary>
    /// <returns>Null when it does not.</returns>
    Task<AccessSubject?> FindAccessTokenSubjectAsync(UserId userId, string securityStamp, CancellationToken cancellationToken);

    /// <summary>Removes the account row, its role links and all refresh tokens.</summary>
    Task DeleteAccountAsync(UserId userId, CancellationToken cancellationToken);
}

/// <summary>Issues the short-lived JWT; implemented by the Api, which owns the signing key.</summary>
public interface IAccessTokenIssuer
{
    /// <param name="sessionId">The refresh-token family the access token belongs to.</param>
    /// <param name="mfaVerified">The session passed a second factor.</param>
    (string Token, DateTimeOffset ExpiresAt) Issue(
        UserId userId,
        IReadOnlyCollection<string> roles,
        string securityStamp,
        Guid sessionId,
        bool mfaVerified);
}
