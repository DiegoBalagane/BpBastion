namespace BpBastion.Application.Abstractions;

/// <summary>
/// Business and query metrics (spec 5.10, NFR-OBS). Every dimension is a member of a small fixed set (detector id,
/// severity, failure code, step, query name, slot): never a user id, a reading value or any other free text, so the
/// number of time series stays bounded and no health data reaches the metrics backend.
/// </summary>
public interface IBpMetrics
{
    /// <summary><c>bp_readings_recorded_total{slot}</c>: a reading was stored (BR-1..BR-4 passed).</summary>
    void ReadingRecorded(string slot);

    /// <summary><c>bp_anomalies_detected_total{detector,severity}</c>: a new alert was stored (not a re-found duplicate).</summary>
    void AnomalyDetected(string detector, string severity);

    /// <summary><c>bp_report_duration_seconds</c>: request to e-mail sent, for a completed report saga.</summary>
    void ReportCompleted(TimeSpan duration);

    /// <summary><c>bp_report_failures_total{code,step}</c>: a report saga ended in Failed.</summary>
    void ReportFailed(string failureCode, string failedStep);

    /// <summary><c>bp_sql_query_duration_seconds{query,outcome}</c>: one hand-written T-SQL batch or procedure call.</summary>
    void SqlQueryExecuted(string query, TimeSpan duration, bool succeeded);
}
