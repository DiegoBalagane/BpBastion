using System.Net.Sockets;
using MailKit;
using BpBastion.Application.Notifications;
using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;

namespace BpBastion.Infrastructure.Notifications;

/// <summary>
/// SMTP adapter (MailKit). One short-lived connection per message: alert mail is rare, and a pooled connection
/// would hold credentials and state across retries. Failures are rethrown as <see cref="NotificationDeliveryException"/>
/// without recipient or server text, because the message lands in logs and in <c>_error</c> queue headers.
/// </summary>
public sealed class SmtpNotificationSender(NotificationOptions options) : INotificationSender
{
    public async Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);

        var smtp = options.Smtp;
        MimeMessage mime;
        try
        {
            mime = Build(message, smtp);
        }
        catch (ParseException)
        {
            throw new NotificationDeliveryException("The e-mail could not be built: invalid recipient address.");
        }

        using var client = new SmtpClient { Timeout = smtp.TimeoutSeconds * 1000 };
        try
        {
            await client.ConnectAsync(smtp.Host, smtp.Port, ToSocketOptions(smtp.Security), cancellationToken);
            if (!string.IsNullOrEmpty(smtp.Username))
            {
                await client.AuthenticateAsync(smtp.Username, smtp.Password, cancellationToken);
            }

            await client.SendAsync(mime, cancellationToken);
            await client.DisconnectAsync(quit: true, CancellationToken.None);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (SmtpCommandException e)
        {
            throw new NotificationDeliveryException($"SMTP command failed with status {(int)e.StatusCode}.");
        }
        catch (Exception e) when (e is SmtpProtocolException or MailKit.Security.AuthenticationException or System.Security.Authentication.AuthenticationException or SocketException or IOException
            or TimeoutException or ServiceNotConnectedException or ServiceNotAuthenticatedException)
        {
            // Type name only: server banners and addresses can appear in the exception text.
            throw new NotificationDeliveryException($"SMTP transport failure ({e.GetType().Name}).");
        }
    }

    private static MimeMessage Build(EmailMessage message, SmtpOptions smtp)
    {
        var mime = new MimeMessage();
        mime.From.Add(new MailboxAddress(smtp.FromName, smtp.FromAddress));
        mime.To.Add(new MailboxAddress(message.ToName ?? string.Empty, message.ToAddress));
        mime.Subject = message.Subject;
        var body = new BodyBuilder { TextBody = message.TextBody, HtmlBody = message.HtmlBody };
        foreach (var attachment in message.Attachments ?? [])
        {
            body.Attachments.Add(attachment.FileName, attachment.Content.ToArray(), ContentType.Parse(attachment.ContentType));
        }

        mime.Body = body.ToMessageBody();
        return mime;
    }

    private static SecureSocketOptions ToSocketOptions(SmtpSecurity security) => security switch
    {
        SmtpSecurity.None => SecureSocketOptions.None,
        SmtpSecurity.StartTls => SecureSocketOptions.StartTls,
        SmtpSecurity.SslOnConnect => SecureSocketOptions.SslOnConnect,
        _ => throw new ArgumentOutOfRangeException(nameof(security), security, null),
    };
}

/// <summary>Behind <c>Notifications:Disabled</c>: drops every message and logs nothing (no addresses, no content).</summary>
public sealed class DisabledNotificationSender : INotificationSender
{
    public Task SendAsync(EmailMessage message, CancellationToken cancellationToken) => Task.CompletedTask;
}

/// <summary>Development-only decorator behind <c>Notifications:SimulateDeliveryFailure</c>: fails every send.</summary>
public sealed class FailingNotificationSender : INotificationSender
{
    public Task SendAsync(EmailMessage message, CancellationToken cancellationToken) =>
        throw new NotificationDeliveryException("Simulated delivery failure (Notifications:SimulateDeliveryFailure).");
}
