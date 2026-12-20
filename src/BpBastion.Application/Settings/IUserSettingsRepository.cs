using BpBastion.Domain.Common;
using BpBastion.Domain.Settings;

namespace BpBastion.Application.Settings;

public interface IUserSettingsRepository
{
    /// <summary>Tracked aggregate (with thresholds) of the user, or null when none were ever saved.</summary>
    Task<UserSettings?> GetAsync(UserId userId, CancellationToken cancellationToken);

    void Add(UserSettings settings);
}
