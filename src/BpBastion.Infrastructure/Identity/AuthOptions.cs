namespace BpBastion.Infrastructure.Identity;

/// <summary>Section "Auth": session lifetimes and lockout. Defaults are safe; every value is range-checked at startup.</summary>
public sealed class AuthOptions
{
    public const string SectionName = "Auth";

    /// <summary>Lifetime of one refresh token; each rotation grants a new one.</summary>
    public int RefreshTokenDays { get; set; } = 7;

    /// <summary>Hard cap of a login session (family), however often it is rotated.</summary>
    public int SessionMaxDays { get; set; } = 30;

    public int MaxFailedAttempts { get; set; } = 5;

    public int LockoutMinutes { get; set; } = 15;

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (RefreshTokenDays is < 1 or > 90)
        {
            errors.Add("Auth:RefreshTokenDays must be 1-90.");
        }

        if (SessionMaxDays < RefreshTokenDays || SessionMaxDays > 365)
        {
            errors.Add("Auth:SessionMaxDays must be at least RefreshTokenDays and at most 365.");
        }

        if (MaxFailedAttempts is < 3 or > 20)
        {
            errors.Add("Auth:MaxFailedAttempts must be 3-20.");
        }

        if (LockoutMinutes is < 1 or > 1440)
        {
            errors.Add("Auth:LockoutMinutes must be 1-1440.");
        }

        return errors;
    }
}
