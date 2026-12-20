using BpBastion.Application.Reports;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace BpBastion.Infrastructure.Reports.Storage;

/// <summary>Readiness: report storage accepts a write (S07b; wired into the health endpoints in S11).</summary>
public sealed class ReportStorageHealthCheck(IReportStorage storage) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            await storage.CheckWritableAsync(cancellationToken);
            return HealthCheckResult.Healthy();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            // Exception text may hold a path: type only.
            return HealthCheckResult.Unhealthy($"Report storage is not writable ({e.GetType().Name}).");
        }
    }
}
