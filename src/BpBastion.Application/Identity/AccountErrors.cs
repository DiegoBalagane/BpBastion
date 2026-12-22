using System.Net.Mail;
using BpBastion.Domain.Common;

namespace BpBastion.Application.Identity;

/// <summary>Stable error codes of authentication and account management (ADR 0005, ADR 0016).</summary>
public static class AccountErrors
{
    public static readonly Error InvalidCredentials = Error.Unauthorized(
        "auth.invalid_credentials",
        "The e-mail or password is incorrect, or the account is temporarily locked.");

    public static readonly Error MfaRequired = Error.Unauthorized(
        "auth.mfa_required", "Enter the code of the authenticator app or a recovery code.");

    public static readonly Error InvalidMfaCode = Error.Unauthorized(
        "auth.invalid_mfa_code", "The code is incorrect.");

    public static readonly Error InvalidAccountToken = Error.Validation(
        "account.invalid_token", "The link is invalid, used or expired. Ask for a new one.");

    public static readonly Error InvalidPassword = Error.Validation(
        "account.invalid_password", "The password is incorrect, or the account is temporarily locked.");

    public static readonly Error WrongMfaCode = Error.Validation(
        "account.invalid_mfa_code", "The code is incorrect, or the account is temporarily locked.");

    public static readonly Error MfaAlreadyEnabled = Error.Conflict(
        "account.mfa_already_enabled", "Two-step verification is already on.");

    public static readonly Error MfaNotEnabled = Error.Conflict(
        "account.mfa_not_enabled", "Two-step verification is off.");

    public static readonly Error MfaSetupMissing = Error.Conflict(
        "account.mfa_setup_missing", "Start the setup of two-step verification first.");

    public static readonly Error MfaRequiredForAdmin = Error.Conflict(
        "account.mfa_required_for_admin", "Two-step verification cannot be turned off for an administrator.");

    public static readonly Error InvalidRefreshToken = Error.Unauthorized(
        "auth.invalid_refresh_token",
        "The session is no longer valid. Sign in again.");

    public static readonly Error InvalidEmail = Error.Validation(
        "account.invalid_email", $"The e-mail address must be valid and at most {AccountRules.EmailMaxLength} characters.");

    public static readonly Error InvalidDisplayName = Error.Validation(
        "account.invalid_display_name",
        $"The display name must be 1–{AccountRules.DisplayNameMaxLength} characters without control characters.");

    public static readonly Error WeakPassword = Error.Validation(
        "account.password_policy",
        $"The password must have {AccountRules.PasswordMinLength}–{AccountRules.PasswordMaxLength} characters, "
        + "at least 5 different ones, and must not equal the e-mail address.");

    public static readonly Error EmailUnavailable = Error.Conflict(
        "account.email_unavailable", "This e-mail address cannot be used.");

    public static readonly Error PasswordRequiredForEmailChange = Error.Validation(
        "account.password_required", "Changing the e-mail address requires the current password.");
}

public static class AccountRoles
{
    public const string Admin = "Admin";
}

/// <summary>Syntactic rules shared by registration and profile updates.</summary>
public static class AccountRules
{
    public const int EmailMaxLength = 254;
    public const int DisplayNameMaxLength = 80;
    public const int PasswordMinLength = 12;
    public const int PasswordMaxLength = 128;

    /// <summary>Returns the trimmed e-mail when it is a plain address (no display name, no comments).</summary>
    public static string? NormalizeEmail(string? email)
    {
        var trimmed = email?.Trim();
        if (string.IsNullOrEmpty(trimmed) || trimmed.Length > EmailMaxLength)
        {
            return null;
        }

        return MailAddress.TryCreate(trimmed, out var parsed)
            && string.Equals(parsed.Address, trimmed, StringComparison.Ordinal)
            && trimmed.Contains('@', StringComparison.Ordinal)
            && trimmed.IndexOf('.', trimmed.IndexOf('@', StringComparison.Ordinal)) > 0
                ? trimmed
                : null;
    }

    public static string? NormalizeDisplayName(string? name)
    {
        var trimmed = name?.Trim();
        return string.IsNullOrEmpty(trimmed)
            || trimmed.Length > DisplayNameMaxLength
            || trimmed.Any(char.IsControl)
                ? null
                : trimmed;
    }
}
