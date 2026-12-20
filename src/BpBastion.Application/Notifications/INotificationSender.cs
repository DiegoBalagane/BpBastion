namespace BpBastion.Application.Notifications;

/// <summary>One outgoing e-mail. The bodies may hold health values (the e-mail is the product); never log them.</summary>
public sealed record EmailMessage(
    string ToAddress,
    string? ToName,
    string Subject,
    string TextBody,
    string HtmlBody,
    IReadOnlyList<EmailAttachment>? Attachments = null);

/// <summary>A file attached to an e-mail (the report PDF). The bytes are health data: never log them.</summary>
public sealed record EmailAttachment(string FileName, string ContentType, ReadOnlyMemory<byte> Content);

/// <summary>Port to the outside world for e-mail (spec 5.2 Notifications). The SMTP adapter lives in Infrastructure.</summary>
public interface INotificationSender
{
    /// <exception cref="NotificationDeliveryException">Delivery failed; the message may be retried.</exception>
    Task SendAsync(EmailMessage message, CancellationToken cancellationToken);
}

/// <summary>
/// Delivery failed. The message deliberately carries no recipient and no transport detail: it ends up in log lines
/// and in the headers of messages in the <c>_error</c> queue.
/// </summary>
public sealed class NotificationDeliveryException : Exception
{
    public NotificationDeliveryException()
    {
    }

    public NotificationDeliveryException(string message)
        : base(message)
    {
    }

    public NotificationDeliveryException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
