namespace BpBastion.Domain.Analysis;

/// <summary>
/// Strategy contract shared by rule, statistical and ML.NET detectors (spec 3.3).
/// Implementations must return <see cref="DetectionOutcome.InsufficientData"/> when
/// <see cref="MinimumData"/> is not met (BR-9); the analysis service also checks it before calling.
/// </summary>
public interface IAnomalyDetector
{
    DetectorId Id { get; }

    MinimumData MinimumData { get; }

    DetectionOutcome Detect(DetectionContext context);
}
