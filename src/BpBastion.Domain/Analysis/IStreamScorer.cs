namespace BpBastion.Domain.Analysis;

/// <summary>Per-point output of a stream anomaly scorer: the alert flag, the raw score and the p-value.</summary>
public readonly record struct StreamScore(bool IsAlert, double Score, double PValue);

/// <summary>
/// Port to the ML.NET time-series transforms (spec 3.3). Implemented by Infrastructure, so the Domain stays free of
/// ML.NET and the detectors' gap handling, warm-up, evidence and wording are testable with a fake scorer (S13).
/// Implementations must be thread-safe and keep no state between calls: the input is the whole series in
/// chronological order, the result has one entry per input point.
/// </summary>
public interface IStreamScorer
{
    /// <summary>Upward spikes: an IID model of the last <paramref name="pValueHistoryLength"/> values.</summary>
    IReadOnlyList<StreamScore> DetectSpikes(IReadOnlyList<double> values, double confidence, int pValueHistoryLength);

    /// <summary>Distribution changes: an exchangeability martingale over the last <paramref name="changeHistoryLength"/> p-values.</summary>
    IReadOnlyList<StreamScore> DetectChangePoints(IReadOnlyList<double> values, double confidence, int changeHistoryLength);
}
