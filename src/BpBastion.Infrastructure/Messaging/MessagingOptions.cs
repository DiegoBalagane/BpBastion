namespace BpBastion.Infrastructure.Messaging;

/// <summary>Section "Messaging": RabbitMQ connection, outbox polling and the consumer resilience policy (NFR-RES).</summary>
public sealed class MessagingOptions
{
    public const string SectionName = "Messaging";

    /// <summary>RabbitMQ unless a single-process host asks for the in-memory bus (ADR 0044).</summary>
    public MessagingTransport Transport { get; set; } = MessagingTransport.RabbitMq;

    public RabbitMqOptions RabbitMq { get; set; } = new();

    public OutboxOptions Outbox { get; set; } = new();

    public RetryOptions Retry { get; set; } = new();

    public MessagingOptions ApplyDefaults()
    {
        if (Retry.RedeliveryIntervals.Count == 0)
        {
            Retry.RedeliveryIntervals = RetryOptions.DefaultRedeliveryIntervals;
        }

        return this;
    }

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (Transport == MessagingTransport.RabbitMq)
        {
            ValidateRabbitMq(errors);
        }

        if (Outbox.QueryDelay <= TimeSpan.Zero || Outbox.QueryDelay > TimeSpan.FromMinutes(1))
        {
            errors.Add("Messaging:Outbox:QueryDelay must be greater than 0 and at most 00:01:00.");
        }

        if (Outbox.QueryTimeout < TimeSpan.FromSeconds(1) || Outbox.QueryTimeout > TimeSpan.FromMinutes(5))
        {
            errors.Add("Messaging:Outbox:QueryTimeout must be 00:00:01-00:05:00.");
        }

        if (Outbox.DuplicateDetectionWindow < TimeSpan.FromMinutes(30) || Outbox.DuplicateDetectionWindow > TimeSpan.FromDays(7))
        {
            errors.Add("Messaging:Outbox:DuplicateDetectionWindow must be 00:30:00-7.00:00:00.");
        }

        if (Retry.ImmediateRetries is < 0 or > 10)
        {
            errors.Add("Messaging:Retry:ImmediateRetries must be 0-10.");
        }

        if (Retry.RedeliveryIntervals.Count is 0 or > 10 || Retry.RedeliveryIntervals.Any(i => i <= TimeSpan.Zero || i > TimeSpan.FromDays(1)))
        {
            errors.Add("Messaging:Retry:RedeliveryIntervals needs 1-10 positive intervals of at most one day.");
        }

        return errors;
    }

    private void ValidateRabbitMq(List<string> errors)
    {
        if (string.IsNullOrWhiteSpace(RabbitMq.Host))
        {
            errors.Add("Messaging:RabbitMq:Host is required.");
        }

        if (RabbitMq.Port is < 1 or > 65535)
        {
            errors.Add("Messaging:RabbitMq:Port must be 1-65535.");
        }

        if (string.IsNullOrWhiteSpace(RabbitMq.Username) || string.IsNullOrEmpty(RabbitMq.Password))
        {
            errors.Add("Messaging:RabbitMq:Username and Messaging:RabbitMq:Password are required (environment or user-secrets).");
        }
    }
}

public enum MessagingTransport
{
    RabbitMq,

    /// <summary>One process, no broker: messages still waiting in memory are lost when it stops.</summary>
    InMemory,
}

public sealed class RabbitMqOptions
{
    public string Host { get; set; } = "127.0.0.1";

    public ushort Port { get; set; } = 5672;

    /// <summary>Management API port; only the Worker queue-length gauge uses it (S11).</summary>
    public ushort ManagementPort { get; set; } = 15672;

    public string VirtualHost { get; set; } = "/";

    public string Username { get; set; } = string.Empty;

    public string Password { get; set; } = string.Empty;
}

public sealed class OutboxOptions
{
    /// <summary>How often the bus outbox delivery service polls when it was not notified of a commit.</summary>
    public TimeSpan QueryDelay { get; set; } = TimeSpan.FromSeconds(1);

    /// <summary>Upper bound of one delivery-service query, including waiting for the outbox row lock.</summary>
    public TimeSpan QueryTimeout { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>How long the consumer inbox remembers a message id to drop duplicates. Must outlast all redeliveries.</summary>
    public TimeSpan DuplicateDetectionWindow { get; set; } = TimeSpan.FromDays(1);
}

public sealed class RetryOptions
{
    /// <summary>NFR-RES: immediate in-process retries per delivery.</summary>
    public int ImmediateRetries { get; set; } = 3;

    /// <summary>NFR-RES default: 1, 5 and 15 minutes.</summary>
    public static readonly IReadOnlyList<TimeSpan> DefaultRedeliveryIntervals =
        [TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(15)];

    /// <summary>
    /// NFR-RES: delays between redeliveries through the Quartz scheduler; exhausted → <c>_error</c> queue.
    /// Empty here on purpose: the configuration binder appends to a pre-filled list, so the default is applied
    /// only when the configuration gives none (<see cref="MessagingOptions.ApplyDefaults"/>).
    /// </summary>
    public IReadOnlyList<TimeSpan> RedeliveryIntervals { get; set; } = [];
}
