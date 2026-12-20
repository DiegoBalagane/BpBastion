namespace BpBastion.Infrastructure.Messaging;

/// <summary>
/// Receive endpoint (queue) names from spec 5.5. MassTransit adds <c>_error</c> and <c>_skipped</c> to each.
/// </summary>
public static class QueueNames
{
    public const string AlertNotifications = "alert-notifications";

    /// <summary>MassTransit's Quartz scheduler endpoint (ADR 0020).</summary>
    public const string Scheduler = "quartz";
}
