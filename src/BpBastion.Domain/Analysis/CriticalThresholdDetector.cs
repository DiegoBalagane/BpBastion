using BpBastion.Domain.Settings;

namespace BpBastion.Domain.Analysis;

/// <summary>
/// BR-7: a session with at least one reading at or above the critical thresholds raises a Critical alert
/// (one per session, however many of its readings are critical). Needs a single reading (BR-9).
/// </summary>
public sealed class CriticalThresholdDetector : IAnomalyDetector
{
    public static readonly DetectorId DetectorIdValue = new("critical-threshold");

    public DetectorId Id => DetectorIdValue;

    public MinimumData MinimumData { get; } = new(1, DataUnit.Readings);

    public DetectionOutcome Detect(DetectionContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (!MinimumData.IsMetBy(context))
        {
            return new DetectionOutcome.InsufficientData(MinimumData, MinimumData.AvailableIn(context));
        }

        var anomalies = new List<Anomaly>();
        foreach (var session in context.Sessions)
        {
            var critical = session.Readings.Count(r => BloodPressureClassifier.IsCritical(r, context.Thresholds));
            if (critical == 0)
            {
                continue;
            }

            anomalies.Add(new Anomaly(
                Id,
                AnomalyType.CriticalReading,
                AnomalySeverity.Critical,
                session.LastMeasuredAtUtc,
                new DataWindow(session.LocalDate, session.LocalDate),
                AnomalyTemplates.Critical(
                    session.LocalDate,
                    session.Slot,
                    context.Thresholds.CriticalSystolicFrom,
                    context.Thresholds.CriticalDiastolicFrom),
                Evidence(session, context.Thresholds, critical),
                AnomalyTemplates.SlotKey(session.Slot)));
        }

        return new DetectionOutcome.Completed(anomalies);
    }

    private static Dictionary<string, decimal> Evidence(SessionSnapshot session, ThresholdProfile thresholds, int critical) => new()
    {
        ["criticalReadings"] = critical,
        ["sessionReadings"] = session.Readings.Count,
        ["maxSystolic"] = session.Readings.Max(r => r.Systolic),
        ["maxDiastolic"] = session.Readings.Max(r => r.Diastolic),
        ["criticalSystolicFrom"] = thresholds.CriticalSystolicFrom,
        ["criticalDiastolicFrom"] = thresholds.CriticalDiastolicFrom,
    };
}
