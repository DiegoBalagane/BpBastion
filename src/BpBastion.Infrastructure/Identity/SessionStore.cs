using BpBastion.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BpBastion.Infrastructure.Identity;

/// <summary>Operations on one user's refresh tokens shared by the account, MFA and operator code.</summary>
internal static class SessionStore
{
    /// <summary>
    /// Serialises everything that rotates or revokes one user's refresh tokens until the current transaction ends
    /// (ADR 0035). Row locks cannot do it: a revocation does not wait for a successor that is not inserted yet.
    /// </summary>
    public static Task<int> LockSessionsAsync(this BpDbContext db, Guid userId, CancellationToken cancellationToken)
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

    /// <summary>Revokes every family of the user except <paramref name="keptFamilyId"/>.</summary>
    public static Task<int> RevokeSessionsAsync(
        this BpDbContext db,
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
}
