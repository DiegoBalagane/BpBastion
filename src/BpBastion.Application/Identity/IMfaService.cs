using BpBastion.Domain.Common;

namespace BpBastion.Application.Identity;

public sealed record MfaStatus(bool Enabled, bool Required, bool SessionVerified, int RecoveryCodesLeft);

/// <summary>What the authenticator app needs: the Base32 secret and the same as an <c>otpauth://</c> link.</summary>
public sealed record MfaSetup(string SharedKey, string AuthenticatorUri);

/// <summary>
/// TOTP second factor with single-use recovery codes (ADR 0040). Mandatory for the Admin role, optional for others.
/// Wrong passwords and codes count towards the lockout and are validation errors, not 401: the caller is signed in.
/// </summary>
public interface IMfaService
{
    Task<Result<MfaStatus>> GetStatusAsync(UserId userId, Guid? sessionId, CancellationToken cancellationToken);

    /// <summary>Creates a new secret. It takes effect only after <see cref="EnableAsync"/> proves the app has it.</summary>
    Task<Result<MfaSetup>> SetupAsync(UserId userId, string password, CancellationToken cancellationToken);

    /// <summary>
    /// Turns the factor on, ends every other session, marks <paramref name="sessionId"/> as verified and returns the
    /// recovery codes, which are shown only this once.
    /// </summary>
    Task<Result<IReadOnlyList<string>>> EnableAsync(UserId userId, string code, Guid? sessionId, CancellationToken cancellationToken);

    /// <summary>Not allowed for an Admin.</summary>
    Task<Result> DisableAsync(UserId userId, string password, string code, Guid? sessionId, CancellationToken cancellationToken);

    Task<Result<IReadOnlyList<string>>> RegenerateRecoveryCodesAsync(UserId userId, string code, CancellationToken cancellationToken);
}
