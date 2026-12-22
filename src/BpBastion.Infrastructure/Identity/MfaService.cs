using BpBastion.Application.Abstractions;
using BpBastion.Application.Identity;
using BpBastion.Domain.Common;
using BpBastion.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace BpBastion.Infrastructure.Identity;

/// <summary>TOTP and recovery codes on top of ASP.NET Core Identity (ADR 0039). Never logs secrets or codes.</summary>
internal sealed class MfaService(
    UserManager<ApplicationUser> users,
    BpDbContext db,
    ITransactionRunner transactions,
    TimeProvider clock) : IMfaService
{
    public const int RecoveryCodeCount = 10;

    /// <summary>Recovery codes do not expire; the column is mandatory because links do.</summary>
    private static readonly DateTimeOffset NoExpiry = new(9999, 1, 1, 0, 0, 0, TimeSpan.Zero);

    public async Task<Result<MfaStatus>> GetStatusAsync(UserId userId, Guid? sessionId, CancellationToken cancellationToken)
    {
        var user = await users.FindByIdAsync(userId.ToString());
        if (user is null)
        {
            return AccountErrors.InvalidRefreshToken;
        }

        var required = await users.IsInRoleAsync(user, AccountRoles.Admin);
        var verified = sessionId is { } family && await db.RefreshTokens
            .AnyAsync(t => t.UserId == user.Id && t.FamilyId == family && t.MfaVerified, cancellationToken);
        var left = await db.AccountTokens.CountAsync(
            t => t.UserId == user.Id && t.Purpose == AccountTokenPurpose.RecoveryCode && t.UsedAtUtc == null,
            cancellationToken);
        return new MfaStatus(user.TwoFactorEnabled, required, user.TwoFactorEnabled && verified, left);
    }

    public async Task<Result<MfaSetup>> SetupAsync(UserId userId, string password, CancellationToken cancellationToken)
    {
        var user = await users.FindByIdAsync(userId.ToString());
        if (user is null)
        {
            return AccountErrors.InvalidRefreshToken;
        }

        if (!await CheckPasswordAsync(user, password))
        {
            return AccountErrors.InvalidPassword;
        }

        if (user.TwoFactorEnabled)
        {
            return AccountErrors.MfaAlreadyEnabled;
        }

        Require(await users.ResetAuthenticatorKeyAsync(user));
        var key = await users.GetAuthenticatorKeyAsync(user)
            ?? throw new InvalidOperationException("The authenticator key was not stored.");
        var label = Uri.EscapeDataString("BP Bastion") + ":" + Uri.EscapeDataString(user.Email!);
        return new MfaSetup(key, $"otpauth://totp/{label}?secret={key}&issuer={Uri.EscapeDataString("BP Bastion")}&digits=6");
    }

    public Task<Result<IReadOnlyList<string>>> EnableAsync(
        UserId userId,
        string code,
        Guid? sessionId,
        CancellationToken cancellationToken) =>
        transactions.ExecuteAsync<Result<IReadOnlyList<string>>>(
            async ct =>
            {
                await db.LockSessionsAsync(userId.Value, ct);
                var user = await users.FindByIdAsync(userId.ToString());
                if (user is null)
                {
                    return AccountErrors.InvalidRefreshToken;
                }

                if (user.TwoFactorEnabled)
                {
                    return AccountErrors.MfaAlreadyEnabled;
                }

                if (await users.GetAuthenticatorKeyAsync(user) is null)
                {
                    return AccountErrors.MfaSetupMissing;
                }

                if (!await CheckTotpAsync(user, code))
                {
                    return AccountErrors.WrongMfaCode;
                }

                Require(await users.SetTwoFactorEnabledAsync(user, true));
                await db.RevokeSessionsAsync(user.Id, sessionId, clock.GetUtcNow(), ct);
                await SetSessionVerifiedAsync(user.Id, sessionId, true, ct);
                return Result.Success(await ReplaceRecoveryCodesAsync(user.Id, ct));
            },
            cancellationToken);

    public Task<Result> DisableAsync(
        UserId userId,
        string password,
        string code,
        Guid? sessionId,
        CancellationToken cancellationToken) =>
        transactions.ExecuteAsync<Result>(
            async ct =>
            {
                await db.LockSessionsAsync(userId.Value, ct);
                var user = await users.FindByIdAsync(userId.ToString());
                if (user is null)
                {
                    return AccountErrors.InvalidRefreshToken;
                }

                if (await users.IsInRoleAsync(user, AccountRoles.Admin))
                {
                    return AccountErrors.MfaRequiredForAdmin;
                }

                if (!user.TwoFactorEnabled)
                {
                    return AccountErrors.MfaNotEnabled;
                }

                if (!await CheckPasswordAsync(user, password))
                {
                    return AccountErrors.InvalidPassword;
                }

                if (!await CheckTotpAsync(user, code))
                {
                    return AccountErrors.WrongMfaCode;
                }

                Require(await users.SetTwoFactorEnabledAsync(user, false));
                Require(await users.ResetAuthenticatorKeyAsync(user));
                await db.AccountTokens
                    .Where(t => t.UserId == user.Id && t.Purpose == AccountTokenPurpose.RecoveryCode)
                    .ExecuteDeleteAsync(ct);
                await db.RevokeSessionsAsync(user.Id, sessionId, clock.GetUtcNow(), ct);
                await SetSessionVerifiedAsync(user.Id, sessionId, false, ct);
                return Result.Success();
            },
            cancellationToken);

    public Task<Result<IReadOnlyList<string>>> RegenerateRecoveryCodesAsync(
        UserId userId,
        string code,
        CancellationToken cancellationToken) =>
        transactions.ExecuteAsync<Result<IReadOnlyList<string>>>(
            async ct =>
            {
                await db.LockSessionsAsync(userId.Value, ct);
                var user = await users.FindByIdAsync(userId.ToString());
                if (user is null)
                {
                    return AccountErrors.InvalidRefreshToken;
                }

                if (!user.TwoFactorEnabled)
                {
                    return AccountErrors.MfaNotEnabled;
                }

                return await CheckTotpAsync(user, code)
                    ? Result.Success(await ReplaceRecoveryCodesAsync(user.Id, ct))
                    : AccountErrors.WrongMfaCode;
            },
            cancellationToken);

    private async Task<bool> CheckPasswordAsync(ApplicationUser user, string password)
    {
        if (password.Length > AccountRules.PasswordMaxLength || await users.IsLockedOutAsync(user))
        {
            return false;
        }

        if (await users.CheckPasswordAsync(user, password))
        {
            return true;
        }

        await users.AccessFailedAsync(user);
        return false;
    }

    private async Task<bool> CheckTotpAsync(ApplicationUser user, string code)
    {
        if (await users.IsLockedOutAsync(user))
        {
            return false;
        }

        if (await users.VerifyTwoFactorTokenAsync(user, TokenOptions.DefaultAuthenticatorProvider, Normalize(code)))
        {
            return true;
        }

        await users.AccessFailedAsync(user);
        return false;
    }

    private Task<int> SetSessionVerifiedAsync(Guid userId, Guid? sessionId, bool verified, CancellationToken cancellationToken)
    {
        var family = sessionId ?? Guid.Empty;
        return db.RefreshTokens
            .Where(t => t.UserId == userId && t.FamilyId == family)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.MfaVerified, verified), cancellationToken);
    }

    private async Task<IReadOnlyList<string>> ReplaceRecoveryCodesAsync(Guid userId, CancellationToken cancellationToken)
    {
        await db.AccountTokens
            .Where(t => t.UserId == userId && t.Purpose == AccountTokenPurpose.RecoveryCode)
            .ExecuteDeleteAsync(cancellationToken);

        var now = clock.GetUtcNow();
        var codes = new List<string>(RecoveryCodeCount);
        for (var i = 0; i < RecoveryCodeCount; i++)
        {
            var code = SecretCodes.NewRecoveryCode();
            codes.Add(code);
            db.AccountTokens.Add(new AccountToken
            {
                Id = Guid.CreateVersion7(now),
                UserId = userId,
                Purpose = AccountTokenPurpose.RecoveryCode,
                TokenHash = SecretCodes.HashRecoveryCode(userId, code),
                CreatedAtUtc = now,
                ExpiresAtUtc = NoExpiry,
            });
        }

        await db.SaveChangesAsync(cancellationToken);
        return codes;
    }

    internal static string Normalize(string code) => code.Replace(" ", string.Empty, StringComparison.Ordinal);

    private static void Require(IdentityResult result)
    {
        if (!result.Succeeded)
        {
            throw new InvalidOperationException("MFA change failed: " + string.Join(',', result.Errors.Select(e => e.Code)));
        }
    }
}
