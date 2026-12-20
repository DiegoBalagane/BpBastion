using OpenTelemetry.Trace;

namespace BpBastion.Infrastructure.Observability;

/// <summary>
/// Drops database spans that have no parent: those are background polling (the MassTransit outbox every second, the
/// Quartz store), not the work of a request, job or consumer, and would bury the real traces. Database work inside a
/// request, job or consumer always has a parent and is sampled by the wrapped sampler.
/// </summary>
internal sealed class OrphanDatabaseSpanSampler(Sampler inner) : Sampler
{
    public override SamplingResult ShouldSample(in SamplingParameters samplingParameters)
    {
        if (samplingParameters.ParentContext.TraceId == default && IsDatabaseSpan(samplingParameters))
        {
            return new SamplingResult(SamplingDecision.Drop);
        }

        return inner.ShouldSample(samplingParameters);
    }

    private static bool IsDatabaseSpan(in SamplingParameters parameters)
    {
        if (parameters.Tags is null)
        {
            return false;
        }

        foreach (var tag in parameters.Tags)
        {
            if (tag.Key is "db.system" or "db.system.name")
            {
                return true;
            }
        }

        return false;
    }
}
