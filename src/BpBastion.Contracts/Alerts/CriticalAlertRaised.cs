namespace BpBastion.Contracts.Alerts;

/// <summary>
/// Integration event: a detector stored a new <c>Critical</c> alert (BR-7). Same shape as <see cref="AlertRaised"/>,
/// but a distinct type, so RabbitMQ gives it its own exchange and the notification consumer reads it from the
/// dedicated <c>alert-notifications-critical</c> queue instead of waiting behind routine alerts (spec 5.4.A step 5,
/// ADR 0021). Critical alerts are published as this type only, never as <see cref="AlertRaised"/>.
/// </summary>
/// <remarks>Ids and classification only, additive versioning only (ADR 0019). The message id equals <see cref="AlertId"/>.</remarks>
/// <param name="AlertId">Id of the stored alert (Guid v7).</param>
/// <param name="UserId">Owner of the alert.</param>
/// <param name="DetectorId">Stable detector id, e.g. <c>critical-threshold</c>.</param>
/// <param name="Severity">Always <c>Critical</c>.</param>
/// <param name="WindowFrom">First local day of the data window the finding covers.</param>
/// <param name="WindowTo">Last local day of the data window.</param>
/// <param name="OccurredAtUtc">When the finding happened (from the data, not the analysis run).</param>
public sealed record CriticalAlertRaised(
    Guid AlertId,
    Guid UserId,
    string DetectorId,
    string Severity,
    DateOnly WindowFrom,
    DateOnly WindowTo,
    DateTimeOffset OccurredAtUtc);
