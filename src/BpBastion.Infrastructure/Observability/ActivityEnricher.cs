using System.Diagnostics;
using Serilog.Core;
using Serilog.Events;

namespace BpBastion.Infrastructure.Observability;

/// <summary>
/// Adds <c>CorrelationId</c> (the W3C trace id of the current activity, the same id the Aspire Dashboard shows),
/// <c>SpanId</c> and the service name. Without an activity (start-up, shutdown) the properties are left out.
/// </summary>
internal sealed class ActivityEnricher(string serviceName) : ILogEventEnricher
{
    public void Enrich(LogEvent logEvent, ILogEventPropertyFactory propertyFactory)
    {
        ArgumentNullException.ThrowIfNull(logEvent);
        ArgumentNullException.ThrowIfNull(propertyFactory);

        logEvent.AddPropertyIfAbsent(propertyFactory.CreateProperty("Service", serviceName));
        if (Activity.Current is { } activity && activity.IdFormat == ActivityIdFormat.W3C)
        {
            logEvent.AddPropertyIfAbsent(propertyFactory.CreateProperty("CorrelationId", activity.TraceId.ToHexString()));
            logEvent.AddPropertyIfAbsent(propertyFactory.CreateProperty("SpanId", activity.SpanId.ToHexString()));
        }
    }
}
