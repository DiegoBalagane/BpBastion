using BpBastion.Domain.Analysis;
using BpBastion.Domain.Common;

namespace BpBastion.Application.Notifications;

/// <summary>Everything the alert e-mail needs, loaded in one round trip. Personal and health data: never logged.</summary>
public sealed record AlertNotificationData(
    AlertId AlertId,
    string DetectorId,
    AnomalySeverity Severity,
    AlertStatus Status,
    DateOnly WindowFrom,
    DateOnly WindowTo,
    string Explanation,
    IReadOnlyDictionary<string, decimal> Evidence,
    string RecipientAddress,
    string RecipientName);

public interface IAlertNotificationReader
{
    /// <summary>
    /// One query joining the alert with its owner's account (no N+1). Scoped to <paramref name="userId"/>:
    /// null when the alert or the account does not exist (e.g. the user erased their data).
    /// </summary>
    Task<AlertNotificationData?> GetAsync(AlertId alertId, UserId userId, CancellationToken cancellationToken);
}
