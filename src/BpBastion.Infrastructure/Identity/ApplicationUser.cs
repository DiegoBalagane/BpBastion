using Microsoft.AspNetCore.Identity;

namespace BpBastion.Infrastructure.Identity;

/// <summary>Identity user; the e-mail doubles as the login name. Holds personal data: never logged.</summary>
public sealed class ApplicationUser : IdentityUser<Guid>
{
    public string DisplayName { get; set; } = string.Empty;

    public DateTimeOffset CreatedAtUtc { get; set; }
}
