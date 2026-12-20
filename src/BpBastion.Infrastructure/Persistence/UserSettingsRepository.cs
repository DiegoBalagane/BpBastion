using BpBastion.Application.Settings;
using BpBastion.Domain.Common;
using BpBastion.Domain.Settings;
using Microsoft.EntityFrameworkCore;

namespace BpBastion.Infrastructure.Persistence;

internal sealed class UserSettingsRepository(BpDbContext db) : IUserSettingsRepository
{
    public Task<UserSettings?> GetAsync(UserId userId, CancellationToken cancellationToken) =>
        db.UserSettings.FirstOrDefaultAsync(s => s.Id == userId, cancellationToken);

    public void Add(UserSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        db.UserSettings.Add(settings);
    }
}
