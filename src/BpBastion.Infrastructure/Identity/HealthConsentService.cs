using BpBastion.Application.Abstractions;
using BpBastion.Application.Privacy;
using BpBastion.Domain.Common;
using BpBastion.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace BpBastion.Infrastructure.Identity;

internal sealed class HealthConsentReader(BpDbContext db) : IHealthConsentReader
{
    public Task<bool> IsActiveAsync(UserId userId, CancellationToken cancellationToken) =>
        db.HealthDataConsents.AnyAsync(
            c => c.UserId == userId.Value && c.WithdrawnAtUtc == null && c.Version == HealthDataConsentPolicy.CurrentVersion,
            cancellationToken);
}

/// <summary>Consent of the caller (ADR 0042). Log lines carry the user id and the version only.</summary>
internal sealed partial class HealthConsentService(
    BpDbContext db,
    ITransactionRunner transactions,
    TimeProvider clock,
    ILogger<HealthConsentService> logger) : IHealthConsentService
{
    public async Task<HealthConsentStatus> GetAsync(UserId userId, CancellationToken cancellationToken)
    {
        var active = await db.HealthDataConsents.AsNoTracking()
            .Where(c => c.UserId == userId.Value && c.WithdrawnAtUtc == null)
            .Select(c => new { c.Version, c.GrantedAtUtc })
            .FirstOrDefaultAsync(cancellationToken);
        return new HealthConsentStatus(
            HealthDataConsentPolicy.CurrentVersion,
            active?.Version == HealthDataConsentPolicy.CurrentVersion,
            active?.Version,
            active?.GrantedAtUtc);
    }

    public async Task<Result> GrantAsync(UserId userId, string version, CancellationToken cancellationToken)
    {
        if (version != HealthDataConsentPolicy.CurrentVersion)
        {
            return ConsentErrors.OutdatedVersion;
        }

        // Under the user's lock: two clicks cannot both insert an active row.
        return await transactions.ExecuteAsync(
            async ct =>
            {
                await db.LockSessionsAsync(userId.Value, ct);
                var inForce = await db.HealthDataConsents.AsNoTracking()
                    .AnyAsync(c => c.UserId == userId.Value && c.WithdrawnAtUtc == null && c.Version == version, ct);
                if (inForce)
                {
                    return Result.Success();
                }

                var now = clock.GetUtcNow();
                await EndAsync(userId.Value, now, ct); // a consent to an older wording
                db.HealthDataConsents.Add(new HealthDataConsent
                {
                    Id = Guid.CreateVersion7(now),
                    UserId = userId.Value,
                    Version = version,
                    GrantedAtUtc = now,
                });
                await db.SaveChangesAsync(ct);
                LogGranted(logger, userId.Value, version);
                return Result.Success();
            },
            cancellationToken);
    }

    public async Task WithdrawAsync(UserId userId, CancellationToken cancellationToken)
    {
        if (await EndAsync(userId.Value, clock.GetUtcNow(), cancellationToken) > 0)
        {
            LogWithdrawn(logger, userId.Value);
        }
    }

    private Task<int> EndAsync(Guid userId, DateTimeOffset now, CancellationToken cancellationToken) =>
        db.HealthDataConsents
            .Where(c => c.UserId == userId && c.WithdrawnAtUtc == null)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.WithdrawnAtUtc, now), cancellationToken);

    [LoggerMessage(Level = LogLevel.Information, Message = "User {UserId} gave consent {Version} to processing health data.")]
    private static partial void LogGranted(ILogger logger, Guid userId, string version);

    [LoggerMessage(Level = LogLevel.Information, Message = "User {UserId} withdrew the consent to processing health data.")]
    private static partial void LogWithdrawn(ILogger logger, Guid userId);
}
