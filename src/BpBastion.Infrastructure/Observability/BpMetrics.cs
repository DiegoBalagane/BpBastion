using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using BpBastion.Application.Abstractions;

namespace BpBastion.Infrastructure.Observability;

/// <summary>Last queue lengths read from RabbitMQ; the observable gauge reads it at every metrics collection.</summary>
public sealed class QueueLengthSnapshot
{
    private volatile IReadOnlyDictionary<string, long> _lengths = new Dictionary<string, long>();

    public void Replace(IReadOnlyDictionary<string, long> lengths) => _lengths = lengths;

    public void Clear() => _lengths = new Dictionary<string, long>();

    internal IEnumerable<Measurement<long>> Measure() =>
        _lengths.Select(pair => new Measurement<long>(pair.Value, new KeyValuePair<string, object?>("queue", pair.Key)));
}

/// <summary>
/// The custom instruments of spec 5.10 under the meter <see cref="MeterName"/>. Instrument names are the spec's
/// (OTLP carries them as they are; a Prometheus exporter would add the unit suffix itself).
/// </summary>
public sealed class BpMetrics : IBpMetrics, IDisposable
{
    public const string MeterName = "BpBastion";

    private static readonly double[] ReportBuckets = [0.5, 1, 2, 5, 10, 20, 30, 60, 120, 300, 600];
    private static readonly double[] SqlBuckets = [0.001, 0.0025, 0.005, 0.01, 0.025, 0.05, 0.1, 0.25, 0.5, 1, 2.5, 5, 15];

    private readonly Meter _meter;
    private readonly Counter<long> _readings;
    private readonly Counter<long> _anomalies;
    private readonly Histogram<double> _reportDuration;
    private readonly Counter<long> _reportFailures;
    private readonly Histogram<double> _sqlDuration;

    public BpMetrics(IMeterFactory meterFactory, QueueLengthSnapshot queues)
    {
        ArgumentNullException.ThrowIfNull(meterFactory);
        ArgumentNullException.ThrowIfNull(queues);

        _meter = meterFactory.Create(MeterName);
        _readings = _meter.CreateCounter<long>("bp_readings_recorded_total", "{reading}", "Readings stored.");
        _anomalies = _meter.CreateCounter<long>("bp_anomalies_detected_total", "{alert}", "New alerts stored, by detector and severity.");
        _reportDuration = _meter.CreateHistogram(
            "bp_report_duration_seconds",
            "s",
            "Doctor report saga: request to e-mail sent.",
            tags: null,
            new InstrumentAdvice<double> { HistogramBucketBoundaries = ReportBuckets });
        _reportFailures = _meter.CreateCounter<long>("bp_report_failures_total", "{report}", "Report sagas that ended in Failed, by code and step.");
        _sqlDuration = _meter.CreateHistogram(
            "bp_sql_query_duration_seconds",
            "s",
            "Hand-written T-SQL batches and procedure calls (Dapper read side, procedures).",
            tags: null,
            new InstrumentAdvice<double> { HistogramBucketBoundaries = SqlBuckets });
        _meter.CreateObservableGauge("bp_queue_length", queues.Measure, "{message}", "Messages waiting in a RabbitMQ queue (read by the Worker).");
    }

    public void ReadingRecorded(string slot) =>
        _readings.Add(1, new KeyValuePair<string, object?>("slot", slot));

    public void AnomalyDetected(string detector, string severity) =>
        _anomalies.Add(1, new KeyValuePair<string, object?>("detector", detector), new KeyValuePair<string, object?>("severity", severity));

    public void ReportCompleted(TimeSpan duration) =>
        _reportDuration.Record(Math.Max(0, duration.TotalSeconds));

    public void ReportFailed(string failureCode, string failedStep) =>
        _reportFailures.Add(1, new KeyValuePair<string, object?>("code", failureCode), new KeyValuePair<string, object?>("step", failedStep));

    public void SqlQueryExecuted(string query, TimeSpan duration, bool succeeded) =>
        _sqlDuration.Record(
            duration.TotalSeconds,
            new KeyValuePair<string, object?>("query", query),
            new KeyValuePair<string, object?>("outcome", succeeded ? "ok" : "error"));

    public void Dispose() => _meter.Dispose();
}
