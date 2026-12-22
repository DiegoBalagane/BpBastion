using System.Security.Cryptography;
using System.Text;
using BpBastion.Application.Abstractions;
using BpBastion.Application.Identity;
using BpBastion.Domain.Common;
using BpBastion.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace BpBastion.Infrastructure.Identity;

/// <summary>
/// ASP.NET Core Identity plus rotating refresh tokens (ADR 0016). Never logs e-mails, passwords or tokens;
/// log lines carry user and family ids only.
/// </summary>
internal sealed partial class AccountService(
    UserManager<ApplicationUser> users,
    BpDbContext db,
    IAccessTokenIssuer tokenIssuer,
    IOptions<AuthOptions> options,
    ITransactionRunner transactions,
    TimeProvider clock,
    ILogger<AccountService> logger) : IAccountService
{
    private const int RefreshTokenBytes = 32;
    private const int MaxRefreshTokenLength = 128;

    private readonly AuthOptions _options = options.Value;

    public async Task<Result> RegisterAsync(string email, string displayName, string password, CancellationToken cancellationToken)
    {
        var normalizedEmail = AccountRules.NormalizeEmail(email);
        if (normalizedEmail is null)
        {
            return AccountErrors.InvalidEmail;
        }

        var name = AccountRules.NormalizeDisplayName(displayName);
        if (name is null)
        {
            return AccountErrors.InvalidDisplayName;
        }

        var now = clock.GetUtcNow();
        var candidate = new ApplicationUser
        {
            Id = Guid.CreateVersion7(now),
            UserName = normalizedEmail,
            Email = normalizedEmail,
            DisplayName = name,
            CreatedAtUtc = now,
        };

        // The policy is checked before the existence test so that both paths answer a weak password the same way.
        foreach (var validator in users.PasswordValidators)
        {
            if (!(await validator.ValidateAsync(users, candidate, password)).Succeeded)
            {
                return AccountErrors.WeakPassword;
            }
        }

        if (await users.FindByEmailAsync(normalizedEmail) is not null)
        {
            // Same work (one hash) and same answer as for a new account: no probing for registered e-mails.
            _ = users.PasswordHasher.HashPassword(candidate, password);
            return Result.Success();
        }

        var created = await users.CreateAsync(candidate, password);
        if (created.Succeeded)
        {
            return Result.Success();
        }

        var codes = created.Errors.Select(e => e.Code).ToArray();
        if (codes.Any(c => c is "DuplicateEmail" or "DuplicateUserName"))
        {
            return Result.Success(); // lost a race with a concurrent registration of the same address
        }

        if (codes.Any(c => c is "InvalidEmail" or "InvalidUserName"))
        {
            return AccountErrors.InvalidEmail;
        }

        if (codes.Any(c => c.StartsWith("Password", StringComparison.Ordinal)))
        {
            return AccountErrors.WeakPassword;
        }

        throw new InvalidOperationException("Account creation failed: " + string.Join(',', codes));
    }

    public async Task<Result<AuthSession>> LoginAsync(string email, string password, CancellationToken cancellationToken)
    {
        var normalizedEmail = AccountRules.NormalizeEmail(email);
        var user = normalizedEmail is null ? null : await users.FindByEmailAsync(normalizedEmail);
        if (user is null || password.Length > AccountRules.PasswordMaxLength)
        {
            BurnHashTime();
            return AccountErrors.InvalidCredentials;
        }

        var verified = await VerifyPasswordAsync(user, password);
        if (verified.IsFailure)
        {
            return verified.Error;
        }

        return await StartSessionAsync(user, cancellationToken);
    }

    public async Task<Result<AuthSession>> RefreshAsync(string refreshToken, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(refreshToken) || refreshToken.Length > MaxRefreshTokenLength)
        {
            return AccountErrors.InvalidRefreshToken;
        }

        var hash = Hash(refreshToken);
        var owner = await db.RefreshTokens
            .Where(t => t.TokenHash == hash)
            .Select(t => (Guid?)t.UserId)
            .FirstOrDefaultAsync(cancellationToken);
        if (owner is not { } userId)
        {
            return AccountErrors.InvalidRefreshToken;
        }

        // One transaction under the user's session lock: a second request with the same token runs only after the
        // successor of the first one is committed, so revoking the family also revokes that successor (ADR 0035).
        return await transactions.ExecuteAsync(
            async ct =>
            {
                await LockSessionsAsync(userId, ct);
                return await RotateAsync(hash, ct);
            },
            cancellationToken);
    }

    private async Task<Result<AuthSession>> RotateAsync(byte[] hash, CancellationToken cancellationToken)
    {
        var row = await db.RefreshTokens.AsNoTracking().FirstOrDefaultAsync(t => t.TokenHash == hash, cancellationToken);
        if (row is null)
        {
            return AccountErrors.InvalidRefreshToken;
        }

        var now = clock.GetUtcNow();
        if (row.UsedAtUtc is not null)
        {
            // A rotated token shows up again: either the legitimate client or a thief holds a stale copy.
            // Both must sign in again, so the whole family dies.
            LogReuse(logger, row.UserId, row.FamilyId);
            await RevokeFamilyAsync(row.FamilyId, now, cancellationToken);
            return AccountErrors.InvalidRefreshToken;
        }

        if (row.RevokedAtUtc is not null || row.ExpiresAtUtc <= now || row.FamilyExpiresAtUtc <= now)
        {
            return AccountErrors.InvalidRefreshToken;
        }

        // Single use also without the lock: the update takes the token only while nobody else has.
        var consumed = await db.RefreshTokens
            .Where(t => t.Id == row.Id && t.UsedAtUtc == null && t.RevokedAtUtc == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.UsedAtUtc, now), cancellationToken);
        if (consumed == 0)
        {
            LogReuse(logger, row.UserId, row.FamilyId);
            await RevokeFamilyAsync(row.FamilyId, now, cancellationToken);
            return AccountErrors.InvalidRefreshToken;
        }

        var user = await users.FindByIdAsync(row.UserId.ToString());
        if (user is null || await users.IsLockedOutAsync(user))
        {
            await RevokeFamilyAsync(row.FamilyId, now, cancellationToken);
            return AccountErrors.InvalidRefreshToken;
        }

        return await IssueAsync(user, row.FamilyId, row.FamilyExpiresAtUtc, now, cancellationToken);
    }

    public async Task LogoutAsync(string? refreshToken, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(refreshToken) || refreshToken.Length > MaxRefreshTokenLength)
        {
            return;
        }

        var hash = Hash(refreshToken);
        var session = await db.RefreshTokens
            .Where(t => t.TokenHash == hash)
            .Select(t => new { t.UserId, t.FamilyId })
            .FirstOrDefaultAsync(cancellationToken);
        if (session is null)
        {
            return;
        }

        // Under the same lock as a rotation, so a refresh running at the same moment cannot outlive the logout.
        await transactions.ExecuteAsync(
            async ct =>
            {
                await LockSessionsAsync(session.UserId, ct);
                return await RevokeFamilyAsync(session.FamilyId, clock.GetUtcNow(), ct);
            },
            cancellationToken);
    }

    public async Task<Result<AccountProfile>> GetProfileAsync(UserId userId, CancellationToken cancellationToken)
    {
        var profile = await db.Users.AsNoTracking()
            .Where(u => u.Id == userId.Value)
            .Select(u => new { u.DisplayName, u.Email, u.CreatedAtUtc })
            .FirstOrDefaultAsync(cancellationToken);
        return profile is null
            ? AccountErrors.InvalidRefreshToken
            : new AccountProfile(profile.DisplayName, profile.Email!, profile.CreatedAtUtc);
    }

    public async Task<Result> UpdateProfileAsync(
        UserId userId,
        string displayName,
        string email,
        string? currentPassword,
        Guid? currentSessionId,
        CancellationToken cancellationToken)
    {
        var user = await users.FindByIdAsync(userId.ToString());
        if (user is null)
        {
            return AccountErrors.InvalidRefreshToken;
        }

        if (!string.Equals(user.Email, email, StringComparison.OrdinalIgnoreCase))
        {
            if (string.IsNullOrEmpty(currentPassword))
            {
                return AccountErrors.PasswordRequiredForEmailChange;
            }

            // Taken before the account row is written: a refresh locks in the same order, so neither deadlocks.
            await LockSessionsAsync(user.Id, cancellationToken);
            var verified = await VerifyPasswordAsync(user, currentPassword);
            if (verified.IsFailure)
            {
                return verified;
            }

            var other = await users.FindByEmailAsync(email);
            if (other is not null && other.Id != user.Id)
            {
                return AccountErrors.EmailUnavailable;
            }

            var emailResult = await users.SetEmailAsync(user, email);
            var nameResult = emailResult.Succeeded ? await users.SetUserNameAsync(user, email) : emailResult;
            if (!nameResult.Succeeded)
            {
                return nameResult.Errors.Any(e => e.Code is "DuplicateEmail" or "DuplicateUserName")
                    ? AccountErrors.EmailUnavailable
                    : AccountErrors.InvalidEmail;
            }

            await RevokeOtherSessionsAsync(user.Id, currentSessionId, clock.GetUtcNow(), cancellationToken);
        }

        if (!string.Equals(user.DisplayName, displayName, StringComparison.Ordinal))
        {
            user.DisplayName = displayName;
            var updated = await users.UpdateAsync(user);
            if (!updated.Succeeded)
            {
                throw new InvalidOperationException("Profile update failed: " + string.Join(',', updated.Errors.Select(e => e.Code)));
            }
        }

        return Result.Success();
    }

    public async Task<Result> ConfirmPasswordAsync(UserId userId, string password, CancellationToken cancellationToken)
    {
        var user = password.Length > AccountRules.PasswordMaxLength ? null : await users.FindByIdAsync(userId.ToString());
        if (user is null)
        {
            BurnHashTime();
            return AccountErrors.InvalidCredentials;
        }

        return await VerifyPasswordAsync(user, password);
    }

    public async Task<bool> IsAccessTokenSubjectValidAsync(UserId userId, string securityStamp, CancellationToken cancellationToken)
    {
        var account = await db.Users.AsNoTracking()
            .Where(u => u.Id == userId.Value)
            .Select(u => new { u.SecurityStamp, u.LockoutEnd })
            .FirstOrDefaultAsync(cancellationToken);
        return account is not null
            && string.Equals(account.SecurityStamp, securityStamp, StringComparison.Ordinal)
            && (account.LockoutEnd is null || account.LockoutEnd <= clock.GetUtcNow());
    }

    public async Task DeleteAccountAsync(UserId userId, CancellationToken cancellationToken)
    {
        await db.RefreshTokens.Where(t => t.UserId == userId.Value).ExecuteDeleteAsync(cancellationToken);
        var user = await users.FindByIdAsync(userId.ToString());
        if (user is null)
        {
            return;
        }

        var deleted = await users.DeleteAsync(user);
        if (!deleted.Succeeded)
        {
            throw new InvalidOperationException("Account deletion failed: " + string.Join(',', deleted.Errors.Select(e => e.Code)));
        }
    }

    /// <summary>Password check with lockout accounting; every failure looks the same to the caller.</summary>
    private async Task<Result> VerifyPasswordAsync(ApplicationUser user, string password)
    {
        var passwordOk = await users.CheckPasswordAsync(user, password);
        if (await users.IsLockedOutAsync(user))
        {
            return AccountErrors.InvalidCredentials;
        }

        if (!passwordOk)
        {
            await users.AccessFailedAsync(user);
            return AccountErrors.InvalidCredentials;
        }

        await users.ResetAccessFailedCountAsync(user);
        return Result.Success();
    }

    private Task<Result<AuthSession>> StartSessionAsync(ApplicationUser user, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        return IssueAsync(user, Guid.CreateVersion7(now), now.AddDays(_options.SessionMaxDays), now, cancellationToken);
    }

    private async Task<Result<AuthSession>> IssueAsync(
        ApplicationUser user,
        Guid familyId,
        DateTimeOffset familyExpiresAt,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var roles = await users.GetRolesAsync(user);
        var stamp = await users.GetSecurityStampAsync(user) ?? string.Empty;
        var (accessToken, accessExpiresAt) = tokenIssuer.Issue(new UserId(user.Id), [.. roles], stamp, familyId);

        var raw = WebEncoders(RandomNumberGenerator.GetBytes(RefreshTokenBytes));
        var expiresAt = now.AddDays(_options.RefreshTokenDays);
        if (expiresAt > familyExpiresAt)
        {
            expiresAt = familyExpiresAt;
        }

        db.RefreshTokens.Add(new RefreshToken
        {
            Id = Guid.CreateVersion7(now),
            UserId = user.Id,
            FamilyId = familyId,
            TokenHash = Hash(raw),
            CreatedAtUtc = now,
            ExpiresAtUtc = expiresAt,
            FamilyExpiresAtUtc = familyExpiresAt,
        });
        await db.SaveChangesAsync(cancellationToken);

        return new AuthSession(accessToken, accessExpiresAt, raw, expiresAt);
    }

    private Task<int> RevokeFamilyAsync(Guid familyId, DateTimeOffset now, CancellationToken cancellationToken) =>
        db.RefreshTokens
            .Where(t => t.FamilyId == familyId && t.RevokedAtUtc == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAtUtc, now), cancellationToken);

    private Task<int> RevokeOtherSessionsAsync(
        Guid userId,
        Guid? keptFamilyId,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        // Guid.Empty is no family, so without a current session every one is revoked.
        var kept = keptFamilyId ?? Guid.Empty;
        return db.RefreshTokens
            .Where(t => t.UserId == userId && t.FamilyId != kept && t.RevokedAtUtc == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAtUtc, now), cancellationToken);
    }

    /// <summary>
    /// Serialises everything that rotates or revokes one user's refresh tokens until the current transaction ends.
    /// Row locks cannot do it: a revocation does not wait for a successor that is not inserted yet.
    /// </summary>
    private Task<int> LockSessionsAsync(Guid userId, CancellationToken cancellationToken)
    {
        var resource = "bp-sessions:" + userId.ToString("N");
        return db.Database.ExecuteSqlAsync(
            $"""
            DECLARE @result int;
            EXEC @result = sys.sp_getapplock @Resource = {resource}, @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 15000;
            IF @result < 0 THROW 51000, 'The session lock was not granted.', 1;
            """,
            cancellationToken);
    }

    private void BurnHashTime() =>
        _ = users.PasswordHasher.HashPassword(new ApplicationUser(), "timing-equalisation-only");

    private static string WebEncoders(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static byte[] Hash(string token) => SHA256.HashData(Encoding.ASCII.GetBytes(token));

    [LoggerMessage(Level = LogLevel.Warning, Message = "Refresh token reuse detected for user {UserId}; session family {FamilyId} revoked.")]
    private static partial void LogReuse(ILogger logger, Guid userId, Guid familyId);
}
