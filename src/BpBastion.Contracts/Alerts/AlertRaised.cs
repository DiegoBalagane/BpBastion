namespace BpBastion.Contracts.Alerts;

/// <summary>
/// Integration event: a detector stored a new alert (spec 5.4.A step 4). Published through the transactional outbox
/// in the same transaction as the alert row; the message id equals <see cref="AlertId"/>, so the consumer inbox
/// drops any duplicate delivery.
/// </summary>
/// <remarks>
/// Ids and classification only: the alert's numbers (evidence) are health data and stay in the database, where a
/// consumer loads them by <see cref="AlertId"/> for the owning <see cref="UserId"/>. Versioning is additive only
/// (ADR 0019): never rename, retype or remove a member, and never move this type to another namespace.
/// </remarks>
/// <param name="AlertId">Id of the stored alert (Guid v7).</param>
/// <param name="UserId">Owner of the alert.</param>
/// <param name="DetectorId">Stable detector id, e.g. <c>critical-threshold</c>.</param>
/// <param name="Severity"><c>Info</c>, <c>Warning</c> or <c>Critical</c>.</param>
/// <param name="WindowFrom">First local day of the data window the finding covers.</param>
/// <param name="WindowTo">Last local day of the data window.</param>
/// <param name="OccurredAtUtc">When the finding happened (from the data, not the analysis run).</param>
public sealed record AlertRaised(
    Guid AlertId,
    Guid UserId,
    string DetectorId,
    string Severity,
    DateOnly WindowFrom,
    DateOnly WindowTo,
    DateTimeOffset OccurredAtUtc);
