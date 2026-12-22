using BpBastion.Application.Abstractions;
using BpBastion.Application.Identity;
using BpBastion.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace BpBastion.Infrastructure.Identity;

public enum AdminCommandOutcome
{
    Done,
    UnknownAccount,
    EmailNotConfirmed,
}

/// <summary>
/// Server-side operator actions (ADR 0040): reachable only from the command line on the server, never over HTTP.
/// Each one is audited in <c>auth.AdminAudit</c> and the log (ids only) and ends every session of the account.
/// </summary>
public sealed partial class AdminAccountCommands(
    UserManager<ApplicationUser> users,
    BpDbContext db,
    ITransactionRunner transactions,
    TimeProvider clock,
    ILogger<AdminAccountCommands> logger)
{
    public const string Grant = "grant";
    public const string Revoke = "revoke";
    public const string ResetMfa = "reset-mfa";

    public Task<AdminCommandOutcome> ExecuteAsync(string action, string email, string operatorName, CancellationToken cancellationToken)
    {
        if (action is not (Grant or Revoke or ResetMfa))
        {
            throw new ArgumentOutOfRangeException(nameof(action), action, "Unknown admin command.");
        }

        return transactions.ExecuteAsync(
            async ct =>
            {
                var user = await users.FindByEmailAsync(email);
                if (user is null)
                {
                    return AdminCommandOutcome.UnknownAccount;
                }

                await db.LockSessionsAsync(user.Id, ct);
                if (action == Grant)
                {
                    if (!user.EmailConfirmed)
                    {
                        return AdminCommandOutcome.EmailNotConfirmed;
                    }

                    if (!await users.IsInRoleAsync(user, AccountRoles.Admin))
                    {
                        Require(await users.AddToRoleAsync(user, AccountRoles.Admin));
                    }
                }
                else if (action == Revoke)
                {
                    if (await users.IsInRoleAsync(user, AccountRoles.Admin))
                    {
                        Require(await users.RemoveFromRoleAsync(user, AccountRoles.Admin));
                    }
                }
                else
                {
                    Require(await users.SetTwoFactorEnabledAsync(user, false));
                    Require(await users.ResetAuthenticatorKeyAsync(user));
                    await db.AccountTokens
                        .Where(t => t.UserId == user.Id && t.Purpose == AccountTokenPurpose.RecoveryCode)
                        .ExecuteDeleteAsync(ct);
                }

                var now = clock.GetUtcNow();
                Require(await users.UpdateSecurityStampAsync(user));
                await db.RevokeSessionsAsync(user.Id, null, now, ct);
                db.AdminAudit.Add(new AdminAuditEntry
                {
                    Id = Guid.CreateVersion7(now),
                    UserId = user.Id,
                    Action = action,
                    Operator = operatorName.Length > 128 ? operatorName[..128] : operatorName,
                    AtUtc = now,
                });
                await db.SaveChangesAsync(ct);
                LogCommand(logger, action, user.Id);
                return AdminCommandOutcome.Done;
            },
            cancellationToken);
    }

    private static void Require(IdentityResult result)
    {
        if (!result.Succeeded)
        {
            throw new InvalidOperationException("Admin command failed: " + string.Join(',', result.Errors.Select(e => e.Code)));
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Audit: admin command {Action} applied to user {UserId}.")]
    private static partial void LogCommand(ILogger logger, string action, Guid userId);
}
