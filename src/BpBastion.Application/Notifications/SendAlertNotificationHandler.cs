using BpBastion.Domain.Analysis;
using BpBastion.Domain.Common;

namespace BpBastion.Application.Notifications;

public enum AlertNotificationOutcome
{
    /// <summary>The e-mail was handed to the mail server.</summary>
    Sent,

    /// <summary>The alert or its owner no longer exists (erased user, purged seed): nothing to send, never retry.</summary>
    SkippedMissing,

    /// <summary>The alert was acknowledged or withdrawn before the message was consumed: the e-mail would be stale.</summary>
    SkippedNotOpen,
}

/// <summary>
/// Use case behind both notification consumers (spec 5.4.A step 4): load the alert with its recipient in one query,
/// render the Polish e-mail, send it. Idempotency comes from the consumer inbox (one message id = one run).
/// </summary>
public sealed class SendAlertNotificationHandler(IAlertNotificationReader reader, INotificationSender sender)
{
    public async Task<AlertNotificationOutcome> HandleAsync(AlertId alertId, UserId userId, CancellationToken cancellationToken)
    {
        var alert = await reader.GetAsync(alertId, userId, cancellationToken);
        if (alert is null)
        {
            return AlertNotificationOutcome.SkippedMissing;
        }

        if (alert.Status != AlertStatus.Open)
        {
            return AlertNotificationOutcome.SkippedNotOpen;
        }

        await sender.SendAsync(AlertEmailTemplate.Render(alert), cancellationToken);
        return AlertNotificationOutcome.Sent;
    }
}
