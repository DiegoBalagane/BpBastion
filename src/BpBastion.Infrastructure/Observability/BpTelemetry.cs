using System.Diagnostics;

namespace BpBastion.Infrastructure.Observability;

/// <summary>Names shared by the telemetry wiring and the code that starts activities of its own.</summary>
public static class BpTelemetry
{
    /// <summary>ActivitySource for work that has no framework instrumentation (the Quartz jobs).</summary>
    public const string ActivitySourceName = "BpBastion";

    /// <summary>MassTransit's ActivitySource and meter name (<c>MassTransit.Monitoring.InstrumentationOptions.MeterName</c>).</summary>
    public const string MassTransitSourceName = "MassTransit";

    public static readonly ActivitySource Source = new(ActivitySourceName);

    /// <summary>Starts a root activity for a scheduled job so its logs, SQL spans and published messages share one trace.</summary>
    public static Activity? StartJob(string jobName) => Source.StartActivity("job " + jobName, ActivityKind.Internal);
}
