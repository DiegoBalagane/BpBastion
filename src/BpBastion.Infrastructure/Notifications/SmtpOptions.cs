namespace BpBastion.Infrastructure.Notifications;

public enum SmtpSecurity
{
    /// <summary>No encryption. Only for a local catcher such as Mailpit; rejected when credentials are set.</summary>
    None,

    /// <summary>Plain connect, then STARTTLS (port 587). Required to succeed.</summary>
    StartTls,

    /// <summary>TLS from the first byte (port 465).</summary>
    SslOnConnect,
}

/// <summary>
/// Section "Notifications": SMTP settings. Credentials come from environment variables or user-secrets only
/// (<c>Notifications__Smtp__Username</c>, <c>Notifications__Smtp__Password</c>) and are never logged.
/// </summary>
public sealed class NotificationOptions
{
    public const string SectionName = "Notifications";

    public SmtpOptions Smtp { get; set; } = new();

    /// <summary>No e-mail at all, for a host that may not send any (ADR 0044). Every send is silently dropped.</summary>
    public bool Disabled { get; set; }

    /// <summary>
    /// Development only: every send fails before reaching the mail server, to exercise retries, redelivery and the
    /// <c>_error</c> queue. Ignored (and rejected at startup) outside Development.
    /// </summary>
    public bool SimulateDeliveryFailure { get; set; }

    public IReadOnlyList<string> Validate(bool isDevelopment)
    {
        var errors = new List<string>();
        if (Disabled)
        {
            return errors;
        }

        if (string.IsNullOrWhiteSpace(Smtp.Host))
        {
            errors.Add("Notifications:Smtp:Host is required.");
        }

        if (Smtp.Port is < 1 or > 65535)
        {
            errors.Add("Notifications:Smtp:Port must be 1-65535.");
        }

        if (string.IsNullOrWhiteSpace(Smtp.FromAddress) || !System.Net.Mail.MailAddress.TryCreate(Smtp.FromAddress, out _))
        {
            errors.Add("Notifications:Smtp:FromAddress must be a valid e-mail address.");
        }

        var hasUser = !string.IsNullOrEmpty(Smtp.Username);
        var hasPassword = !string.IsNullOrEmpty(Smtp.Password);
        if (hasUser != hasPassword)
        {
            errors.Add("Notifications:Smtp:Username and Notifications:Smtp:Password must be set together (environment or user-secrets).");
        }

        if (hasUser && Smtp.Security == SmtpSecurity.None)
        {
            errors.Add("Notifications:Smtp credentials require Security StartTls or SslOnConnect (no credentials in clear text).");
        }

        if (Smtp.TimeoutSeconds is < 1 or > 300)
        {
            errors.Add("Notifications:Smtp:TimeoutSeconds must be 1-300.");
        }

        if (SimulateDeliveryFailure && !isDevelopment)
        {
            errors.Add("Notifications:SimulateDeliveryFailure is allowed in Development only.");
        }

        return errors;
    }
}

public sealed class SmtpOptions
{
    public string Host { get; set; } = "127.0.0.1";

    public int Port { get; set; } = 1025;

    public SmtpSecurity Security { get; set; } = SmtpSecurity.None;

    public string Username { get; set; } = string.Empty;

    public string Password { get; set; } = string.Empty;

    public string FromAddress { get; set; } = "alerts@bpbastion.local";

    public string FromName { get; set; } = "BP Bastion";

    public int TimeoutSeconds { get; set; } = 20;
}
