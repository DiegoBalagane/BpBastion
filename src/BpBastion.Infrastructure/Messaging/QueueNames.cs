namespace BpBastion.Infrastructure.Messaging;

/// <summary>
/// Receive endpoint (queue) names from spec 5.5. MassTransit adds <c>_error</c> and <c>_skipped</c> to each.
/// </summary>
public static class QueueNames
{
    public const string AlertNotifications = "alert-notifications";

    /// <summary>Critical alerts (BR-7) only: a separate queue so they never wait behind routine alerts (ADR 0021).</summary>
    public const string AlertNotificationsCritical = "alert-notifications-critical";

    /// <summary>Doctor report saga (spec 5.4.B, ADR 0022).</summary>
    public const string ReportSaga = "report-saga";

    public const string ReportCollect = "report-collect";

    public const string ReportRender = "report-render";

    public const string ReportEmail = "report-email";

    /// <summary>ML.NET analysis commands: nightly batch and on-demand runs (spec 5.4.D, ADR 0025).</summary>
    public const string AnalysisBatch = "analysis-batch";

    /// <summary>Slot reminders (spec 5.4.C, ADR 0024).</summary>
    public const string Reminders = "reminders";

    /// <summary>Confirmation and password-reset e-mails (ADR 0039).</summary>
    public const string AccountEmail = "account-email";

    /// <summary>Suffix MassTransit gives the dead-letter queue of every receive endpoint.</summary>
    public const string ErrorSuffix = "_error";

    /// <summary>
    /// Queues whose <c>_error</c> queue the admin replay may drain. An allowlist, never a caller-supplied name, so
    /// the replay cannot touch another vhost queue. Add each new consumer queue here (spec 5.5).
    /// </summary>
    public static readonly IReadOnlyList<string> Replayable =
        [AlertNotifications, AlertNotificationsCritical, ReportSaga, ReportCollect, ReportRender, ReportEmail, Reminders, AnalysisBatch, AccountEmail];

    /// <summary>MassTransit's Quartz scheduler endpoint (ADR 0020).</summary>
    public const string Scheduler = "quartz";
}
