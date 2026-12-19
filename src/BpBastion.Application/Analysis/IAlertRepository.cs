using BpBastion.Domain.Analysis;
using BpBastion.Domain.Common;

namespace BpBastion.Application.Analysis;

public interface IAlertRepository
{
    /// <summary>Tracked alert of this user, or <c>null</c> (a foreign id looks the same as a missing one).</summary>
    Task<Alert?> GetByUserAndIdAsync(UserId userId, AlertId id, CancellationToken cancellationToken);

    /// <summary>Newest first, at most <paramref name="limit"/> rows; <paramref name="status"/> <c>null</c> means all.</summary>
    Task<IReadOnlyList<AlertView>> ListAsync(UserId userId, AlertStatus? status, int limit, CancellationToken cancellationToken);

    /// <summary>
    /// BR-13: stores the alerts whose dedup key is not stored yet and returns how many were new. Safe under
    /// concurrent callers: a unique-key violation means another caller stored the same alert and is ignored.
    /// </summary>
    Task<int> AddNewAsync(IReadOnlyList<Alert> alerts, CancellationToken cancellationToken);
}
