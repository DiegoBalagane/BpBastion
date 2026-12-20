namespace BpBastion.Infrastructure.Observability;

/// <summary>Section "Telemetry": OTLP export, trace sampling and the queue-length poll (spec 5.10).</summary>
public sealed class TelemetryOptions
{
    public const string SectionName = "Telemetry";

    public OtlpOptions Otlp { get; set; } = new();

    public TracingOptions Tracing { get; set; } = new();

    /// <summary>How often the Worker reads the queue lengths from the RabbitMQ management API.</summary>
    public TimeSpan QueuePollInterval { get; set; } = TimeSpan.FromSeconds(15);

    /// <summary>
    /// The endpoint comes from <c>Telemetry:Otlp:Endpoint</c> or, when that is empty, from the standard
    /// <c>OTEL_EXPORTER_OTLP_ENDPOINT</c> variable. Empty = no export (logs still go to the console).
    /// </summary>
    public Uri? ResolveOtlpEndpoint(Func<string, string?> environment)
    {
        ArgumentNullException.ThrowIfNull(environment);
        var raw = string.IsNullOrWhiteSpace(Otlp.Endpoint) ? environment("OTEL_EXPORTER_OTLP_ENDPOINT") : Otlp.Endpoint;
        return Uri.TryCreate(raw, UriKind.Absolute, out var uri) ? uri : null;
    }

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (Tracing.SampleRatio is < 0 or > 1)
        {
            errors.Add("Telemetry:Tracing:SampleRatio must be between 0 and 1.");
        }

        if (QueuePollInterval < TimeSpan.FromSeconds(1) || QueuePollInterval > TimeSpan.FromHours(1))
        {
            errors.Add("Telemetry:QueuePollInterval must be 00:00:01-01:00:00.");
        }

        if (!string.IsNullOrWhiteSpace(Otlp.Endpoint) && !Uri.TryCreate(Otlp.Endpoint, UriKind.Absolute, out _))
        {
            errors.Add("Telemetry:Otlp:Endpoint must be an absolute URL.");
        }

        return errors;
    }
}

public sealed class OtlpOptions
{
    public string Endpoint { get; set; } = string.Empty;
}

public sealed class TracingOptions
{
    /// <summary>Head sampling ratio for new traces (1 = all). A trace that already has a sampled parent stays sampled.</summary>
    public double SampleRatio { get; set; } = 1.0;
}
