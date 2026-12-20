using BpBastion.Application.Identity;
using Microsoft.AspNetCore.Identity;

namespace BpBastion.Infrastructure.Identity;

/// <summary>
/// Length-based policy (NIST SP 800-63B style) without composition rules: 12–128 characters, at least five
/// distinct ones, not the e-mail address. The upper bound keeps the PBKDF2 input (and the request) bounded.
/// </summary>
internal sealed class BoundedPasswordValidator : IPasswordValidator<ApplicationUser>
{
    public Task<IdentityResult> ValidateAsync(UserManager<ApplicationUser> manager, ApplicationUser user, string? password)
    {
        if (password is null
            || password.Length is < AccountRules.PasswordMinLength or > AccountRules.PasswordMaxLength
            || password.Distinct().Count() < 5
            || string.Equals(password, user.Email, StringComparison.OrdinalIgnoreCase))
        {
            return Task.FromResult(IdentityResult.Failed(new IdentityError { Code = "PasswordPolicy", Description = "Password policy." }));
        }

        return Task.FromResult(IdentityResult.Success);
    }
}
