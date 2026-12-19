using BpBastion.Application.Settings;
using BpBastion.Domain.Common;
using Microsoft.EntityFrameworkCore;

namespace BpBastion.Infrastructure.Persistence;

internal sealed class UserSettingsReader(BpDbContext db) : IUserSettingsReader
{
    public async Task<EffectiveUserSettings> GetAsync(UserId userId, CancellationToken cancellationToken)
    {
        // Projected in SQL: the threshold profile is not needed here.
        var saved = await db.UserSettings
            .AsNoTracking()
            .Where(s => s.Id == userId)
            .Select(s => new { s.TimeZoneId, s.MorningSlotTime, s.EveningSlotTime, s.GraceMinutes })
            .FirstOrDefaultAsync(cancellationToken);

        return saved is null
            ? EffectiveUserSettings.Default
            : new EffectiveUserSettings(
                saved.TimeZoneId,
                saved.MorningSlotTime,
                saved.EveningSlotTime,
                TimeSpan.FromMinutes(saved.GraceMinutes));
    }
}
