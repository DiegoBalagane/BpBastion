using BpBastion.Domain.Common;

namespace BpBastion.Application.Settings;

public interface IUserSettingsReader
{
    /// <summary>Returns the user's saved settings, or <see cref="EffectiveUserSettings.Default"/> when none exist.</summary>
    Task<EffectiveUserSettings> GetAsync(UserId userId, CancellationToken cancellationToken);
}
