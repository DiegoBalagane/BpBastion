using System.Security.Cryptography;
using System.Text;
using BpBastion.Application.Abstractions;
using BpBastion.Application.Identity;
using BpBastion.Application.Privacy;
using BpBastion.Contracts.Accounts;
using BpBastion.Domain.Common;
using BpBastion.Infrastructure.Persistence;
using MassTransit;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace BpBastion.Infrastructure.Identity;

/// <summary>
/// ASP.NET Core Identity plus rotating refresh tokens (ADR 0016), e-mail links and the login second factor (ADR 0040). Never logs e-mails, passwords or tokens;
/// log lines carry user and family ids only.
/// </summary>
internal sealed partial class AccountService(
    UserManager<ApplicationUser> users,
    BpDbContext db,
    IAccessTokenIssuer tokenIssuer,
    IOptions<AuthOptions> options,
    ITransactionRunner transactions,
    IPublishEndpoint publisher,
    TimeProvider clock,
    ILogger<AccountService> logger) : IAccountService
{
    private const int RefreshTokenBytes = 32;
    private const int MaxRefreshTokenLength = 128;
    private const int MaxMfaCodeLength = 32;

    private readonly AuthOptions _options = options.Value;

    public async Task<Result> RegisterAsync(
        string email,
        string displayName,
        string password,
        string? healthConsentVersion,
        CancellationToken cancellationToken)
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

        // Before anything looks the address up, so the answer says nothing about it.
        if (healthConsentVersion is null)
        {
            return ConsentErrors.Required;
        }

        if (healthConsentVersion != HealthDataConsentPolicy.CurrentVersion)
        {
            return ConsentErrors.OutdatedVersion;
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
            // Only for an account this request created: nobody can record consent for somebody else's account.
            db.HealthDataConsents.Add(new HealthDataConsent
            {
                Id = Guid.CreateVersion7(now),
                UserId = candidate.Id,
                Version = healthConsentVersion,
                GrantedAtUtc = now,
            });
            await db.SaveChangesAsync(cancellationToken);
            await QueueEmailAsync(candidate.Id, AccountTokenPurpose.EmailConfirmation, null, cancellationToken);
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

    public async Task RequestConfirmationAsync(string email, CancellationToken cancellationToken)
    {
        var normalizedEmail = AccountRules.NormalizeEmail(email);
        var user = normalizedEmail is null ? null : await users.FindByEmailAsync(normalizedEmail);
        if (user is { EmailConfirmed: false })
        {
            await QueueEmailAsync(user.Id, AccountTokenPurpose.EmailConfirmation, null, cancellationToken);
        }
    }

    public async Task RequestPasswordResetAsync(string email, CancellationToken cancellationToken)
    {
        var normalizedEmail = AccountRules.NormalizeEmail(email);
        var user = normalizedEmail is null ? null : await users.FindByEmailAsync(normalizedEmail);
        if (user is not null)
        {
            await QueueEmailAsync(user.Id, AccountTokenPurpose.PasswordReset, null, cancellationToken);
        }
    }

    public async Task<Result> ConfirmEmailAsync(string token, string password, CancellationToken cancellationToken)
    {
        var link = await FindLinkAsync(
            token, AccountTokenPurpose.EmailConfirmation, AccountTokenPurpose.EmailChange, cancellationToken);
        if (link is null)
        {
            return AccountErrors.InvalidAccountToken;
        }

        return await transactions.ExecuteAsync(
            async ct =>
            {
                await db.LockSessionsAsync(link.UserId, ct);
                var user = await users.FindByIdAsync(link.UserId.ToString());
                if (user is null || password.Length > AccountRules.PasswordMaxLength)
                {
                    BurnHashTime();
                    return AccountErrors.InvalidCredentials;
                }

                var verified = await VerifyPasswordAsync(user, password);
                if (verified.IsFailure)
                {
                    return verified;
                }

                if (!await ConsumeAsync(link.Id, ct))
                {
                    return AccountErrors.InvalidAccountToken;
                }

                if (link.Purpose == AccountTokenPurpose.EmailChange)
                {
                    var newEmail = link.NewEmail!;
                    var other = await users.FindByEmailAsync(newEmail);
                    if (other is not null && other.Id != user.Id)
                    {
                        return AccountErrors.EmailUnavailable;
                    }

                    Require(await users.SetEmailAsync(user, newEmail));
                    Require(await users.SetUserNameAsync(user, newEmail));
                    await db.RevokeSessionsAsync(user.Id, null, clock.GetUtcNow(), ct);
                }

                user.EmailConfirmed = true;
                Require(await users.UpdateAsync(user));
                return Result.Success();
            },
            cancellationToken);
    }

    public async Task<Result> ResetPasswordAsync(string token, string password, CancellationToken cancellationToken)
    {
        var link = await FindLinkAsync(token, AccountTokenPurpose.PasswordReset, null, cancellationToken);
        if (link is null)
        {
            return AccountErrors.InvalidAccountToken;
        }

        var candidate = await users.FindByIdAsync(link.UserId.ToString());
        if (candidate is null)
        {
            return AccountErrors.InvalidAccountToken;
        }

        // Checked before the link is used up, so a weak password can be corrected with the same link.
        foreach (var validator in users.PasswordValidators)
        {
            if (!(await validator.ValidateAsync(users, candidate, password)).Succeeded)
            {
                return AccountErrors.WeakPassword;
            }
        }

        return await transactions.ExecuteAsync(
            async ct =>
            {
                await db.LockSessionsAsync(link.UserId, ct);
                var user = await users.FindByIdAsync(link.UserId.ToString());
                if (user is null || !await ConsumeAsync(link.Id, ct))
                {
                    return AccountErrors.InvalidAccountToken;
                }

                // Whoever registered an address they cannot read did not give the owner's consent (ADR 0042).
                if (!user.EmailConfirmed)
                {
                    await db.HealthDataConsents.Where(c => c.UserId == user.Id).ExecuteDeleteAsync(ct);
                }

                user.PasswordHash = users.PasswordHasher.HashPassword(user, password);
                user.EmailConfirmed = true;
                user.LockoutEnd = null;
                user.AccessFailedCount = 0;
                Require(await users.UpdateSecurityStampAsync(user)); // saves the whole row and kills access tokens

                var now = clock.GetUtcNow();
                await db.RevokeSessionsAsync(user.Id, null, now, ct);
                // Every other pending link dies too, an e-mail change started by whoever had a session included.
                await db.AccountTokens
                    .Where(t => t.UserId == user.Id && t.Purpose != AccountTokenPurpose.RecoveryCode && t.UsedAtUtc == null)
                    .ExecuteUpdateAsync(s => s.SetProperty(t => t.UsedAtUtc, now), ct);
                return Result.Success();
            },
            cancellationToken);
    }

    public async Task<Result<AuthSession>> LoginAsync(string email, string password, string? mfaCode, CancellationToken cancellationToken)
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

        // Same answer as a wrong password: anything else would tell whether this address just got an account.
        if (!user.EmailConfirmed)
        {
            return AccountErrors.InvalidCredentials;
        }

        if (!user.TwoFactorEnabled)
        {
            return await StartSessionAsync(user, mfaVerified: false, cancellationToken);
        }

        if (string.IsNullOrWhiteSpace(mfaCode))
        {
            return AccountErrors.MfaRequired;
        }

        if (!await VerifySecondFactorAsync(user, mfaCode, cancellationToken))
        {
            await users.AccessFailedAsync(user);
            return AccountErrors.InvalidMfaCode;
        }

        await users.ResetAccessFailedCountAsync(user);
        return await StartSessionAsync(user, mfaVerified: true, cancellationToken);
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
                await db.LockSessionsAsync(userId, ct);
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

        return await IssueAsync(user, row.FamilyId, row.FamilyExpiresAtUtc, row.MfaVerified, now, cancellationToken);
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
                await db.LockSessionsAsync(session.UserId, ct);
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
        if (profile is null)
        {
            return AccountErrors.InvalidRefreshToken;
        }

        var now = clock.GetUtcNow();
        var pending = await db.AccountTokens.AsNoTracking()
            .Where(t => t.UserId == userId.Value && t.Purpose == AccountTokenPurpose.EmailChange
                && t.UsedAtUtc == null && t.ExpiresAtUtc > now)
            .OrderByDescending(t => t.CreatedAtUtc)
            .Select(t => t.NewEmail)
            .FirstOrDefaultAsync(cancellationToken);
        return new AccountProfile(profile.DisplayName, profile.Email!, profile.CreatedAtUtc, pending);
    }

    public async Task<Result> UpdateProfileAsync(
        UserId userId,
        string displayName,
        string email,
        string? currentPassword,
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
            await db.LockSessionsAsync(user.Id, cancellationToken);
            var verified = await VerifyPasswordAsync(user, currentPassword);
            if (verified.IsFailure)
            {
                return verified;
            }

            var other = await users.FindByEmailAsync(email);
            // Nothing changes yet: the new address gets a link. A taken address gets nothing, and the caller cannot
            // tell the two apart.
            if (other is null || other.Id == user.Id)
            {
                await QueueEmailAsync(user.Id, AccountTokenPurpose.EmailChange, email, cancellationToken);
            }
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

    public async Task<AccessSubject?> FindAccessTokenSubjectAsync(
        UserId userId,
        string securityStamp,
        CancellationToken cancellationToken)
    {
        var account = await db.Users.AsNoTracking()
            .Where(u => u.Id == userId.Value)
            .Select(u => new
            {
                u.SecurityStamp,
                u.LockoutEnd,
                // Same round trip as the stamp check, so a withdrawal applies to the very next request.
                HealthConsent = db.HealthDataConsents.Any(c =>
                    c.UserId == u.Id && c.WithdrawnAtUtc == null && c.Version == HealthDataConsentPolicy.CurrentVersion),
            })
            .FirstOrDefaultAsync(cancellationToken);
        return account is not null
            && string.Equals(account.SecurityStamp, securityStamp, StringComparison.Ordinal)
            && (account.LockoutEnd is null || account.LockoutEnd <= clock.GetUtcNow())
                ? new AccessSubject(account.HealthConsent)
                : null;
    }

    public async Task DeleteAccountAsync(UserId userId, CancellationToken cancellationToken)
    {
        await db.RefreshTokens.Where(t => t.UserId == userId.Value).ExecuteDeleteAsync(cancellationToken);
        await db.AccountTokens.Where(t => t.UserId == userId.Value).ExecuteDeleteAsync(cancellationToken);
        await db.AdminAudit.Where(a => a.UserId == userId.Value).ExecuteDeleteAsync(cancellationToken);
        await db.HealthDataConsents.Where(c => c.UserId == userId.Value).ExecuteDeleteAsync(cancellationToken);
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

        // With a second factor the counter is cleared only after the code, or a known password would allow
        // unlimited guesses of the code.
        if (!user.TwoFactorEnabled)
        {
            await users.ResetAccessFailedCountAsync(user);
        }

        return Result.Success();
    }

    private async Task<bool> VerifySecondFactorAsync(ApplicationUser user, string code, CancellationToken cancellationToken)
    {
        if (code.Length > MaxMfaCodeLength)
        {
            return false;
        }

        if (await users.VerifyTwoFactorTokenAsync(user, TokenOptions.DefaultAuthenticatorProvider, MfaService.Normalize(code)))
        {
            return true;
        }

        var hash = SecretCodes.HashRecoveryCode(user.Id, code);
        var now = clock.GetUtcNow();
        var used = await db.AccountTokens
            .Where(t => t.UserId == user.Id && t.Purpose == AccountTokenPurpose.RecoveryCode
                && t.TokenHash == hash && t.UsedAtUtc == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.UsedAtUtc, now), cancellationToken);
        return used == 1;
    }

    /// <summary>
    /// Stores a pending request and, in the same SaveChanges, the command that makes the Worker e-mail it. Above the
    /// hourly cap nothing happens, and the caller answers as usual.
    /// </summary>
    private async Task QueueEmailAsync(Guid userId, AccountTokenPurpose purpose, string? newEmail, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var hourAgo = now.AddHours(-1);
        var recent = await db.AccountTokens.CountAsync(
            t => t.UserId == userId && t.Purpose == purpose && t.CreatedAtUtc > hourAgo, cancellationToken);
        if (recent >= _options.AccountEmailsPerHour)
        {
            return;
        }

        // Housekeeping on the way: expired links of this account are of no use to anybody.
        var stale = now.AddDays(-1);
        await db.AccountTokens
            .Where(t => t.UserId == userId && t.ExpiresAtUtc < stale)
            .ExecuteDeleteAsync(cancellationToken);
        if (purpose == AccountTokenPurpose.EmailChange)
        {
            // Only the latest requested address can be confirmed.
            await db.AccountTokens
                .Where(t => t.UserId == userId && t.Purpose == purpose && t.UsedAtUtc == null)
                .ExecuteUpdateAsync(s => s.SetProperty(t => t.UsedAtUtc, now), cancellationToken);
        }

        var request = new AccountToken
        {
            Id = Guid.CreateVersion7(now),
            UserId = userId,
            Purpose = purpose,
            NewEmail = newEmail,
            CreatedAtUtc = now,
            ExpiresAtUtc = purpose == AccountTokenPurpose.PasswordReset
                ? now.AddMinutes(_options.PasswordResetMinutes)
                : now.AddHours(_options.EmailConfirmationHours),
        };
        db.AccountTokens.Add(request);
        await publisher.Publish(
            new AccountEmailRequested(request.Id, userId),
            context => context.MessageId = request.Id,
            cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
    }

    private async Task<AccountToken?> FindLinkAsync(
        string token,
        AccountTokenPurpose purpose,
        AccountTokenPurpose? alternative,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(token) || token.Length > MaxRefreshTokenLength)
        {
            return null;
        }

        var hash = SecretCodes.Hash(token);
        var now = clock.GetUtcNow();
        var other = alternative ?? purpose;
        return await db.AccountTokens.AsNoTracking().FirstOrDefaultAsync(
            t => t.TokenHash == hash && (t.Purpose == purpose || t.Purpose == other)
                && t.UsedAtUtc == null && t.ExpiresAtUtc > now,
            cancellationToken);
    }

    private async Task<bool> ConsumeAsync(Guid tokenId, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        return await db.AccountTokens
            .Where(t => t.Id == tokenId && t.UsedAtUtc == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.UsedAtUtc, now), cancellationToken) == 1;
    }

    private static void Require(IdentityResult result)
    {
        if (!result.Succeeded)
        {
            throw new InvalidOperationException("Account change failed: " + string.Join(',', result.Errors.Select(e => e.Code)));
        }
    }

    private Task<Result<AuthSession>> StartSessionAsync(ApplicationUser user, bool mfaVerified, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        return IssueAsync(user, Guid.CreateVersion7(now), now.AddDays(_options.SessionMaxDays), mfaVerified, now, cancellationToken);
    }

    private async Task<Result<AuthSession>> IssueAsync(
        ApplicationUser user,
        Guid familyId,
        DateTimeOffset familyExpiresAt,
        bool mfaVerified,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var secondFactor = mfaVerified && user.TwoFactorEnabled;
        var roles = await users.GetRolesAsync(user);
        var stamp = await users.GetSecurityStampAsync(user) ?? string.Empty;
        // An administrator who has not passed a second factor signs in as an ordinary user (ADR 0040).
        var (accessToken, accessExpiresAt) = tokenIssuer.Issue(
            new UserId(user.Id),
            [.. roles.Where(r => secondFactor || r != AccountRoles.Admin)],
            stamp,
            familyId,
            secondFactor);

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
            MfaVerified = mfaVerified,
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


    private void BurnHashTime() =>
        _ = users.PasswordHasher.HashPassword(new ApplicationUser(), "timing-equalisation-only");

    private static string WebEncoders(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static byte[] Hash(string token) => SHA256.HashData(Encoding.ASCII.GetBytes(token));

    [LoggerMessage(Level = LogLevel.Warning, Message = "Refresh token reuse detected for user {UserId}; session family {FamilyId} revoked.")]
    private static partial void LogReuse(ILogger logger, Guid userId, Guid familyId);
}
