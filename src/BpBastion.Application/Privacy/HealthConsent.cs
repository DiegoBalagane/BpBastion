using BpBastion.Domain.Common;

namespace BpBastion.Application.Privacy;

/// <summary>
/// The explicit consent to processing health data (GDPR art. 9(2)(a), ADR 0043).
/// </summary>
public static class HealthDataConsentPolicy
{
    /// <summary>
    /// Version of the consent wording and privacy policy shown to the user. Change it together with the web constant
    /// <c>CONSENT_VERSION</c> when the purposes, data or recipients change: every user is then asked again.
    /// </summary>
    public const string CurrentVersion = "2026-12-22";
}

public static class ConsentErrors
{
    public static readonly Error Required = Error.Validation(
        "consent.required", "Consent to processing health data is required.");

    public static readonly Error OutdatedVersion = Error.Validation(
        "consent.outdated_version", "The consent wording has changed. Reload the page and read the current one.");
}

/// <param name="Granted">The current version has been accepted and not withdrawn.</param>
/// <param name="GrantedVersion">Version of the consent that is in force, possibly an older one; null when none is.</param>
public sealed record HealthConsentStatus(
    string CurrentVersion,
    bool Granted,
    string? GrantedVersion,
    DateTimeOffset? GrantedAt);

/// <summary>Asked by background work before it processes somebody's health data.</summary>
public interface IHealthConsentReader
{
    Task<bool> IsActiveAsync(UserId userId, CancellationToken cancellationToken);
}

/// <summary>The caller's own consent: read, give, withdraw.</summary>
public interface IHealthConsentService
{
    Task<HealthConsentStatus> GetAsync(UserId userId, CancellationToken cancellationToken);

    Task<Result> GrantAsync(UserId userId, string version, CancellationToken cancellationToken);

    /// <summary>Ends the consent in force. Nothing is erased: erasure is the account deletion.</summary>
    Task WithdrawAsync(UserId userId, CancellationToken cancellationToken);
}
