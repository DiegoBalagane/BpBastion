namespace BpBastion.Domain.Analysis;

/// <summary>
/// Parameters of the ML.NET detectors <c>mlnet-spike</c> and <c>mlnet-changepoint</c> (spec 3.3, ADR 0025).
/// Bound from <c>Analysis:Ml</c>. The defaults come from the multi-seed comparison recorded in the ADR.
/// </summary>
public sealed class MlDetectionOptions
{
    /// <summary>
    /// BR-9 minimum and warm-up: both detectors need this many days with data, and the first this many points of the
    /// series only feed the detector's history (they can never be flagged). Also the days of context loaded before
    /// the evaluated range, so a finding does not depend on when the analysis ran.
    /// </summary>
    public int TrainingWindowDays { get; set; } = 30;

    /// <summary>Upper bound of <see cref="EvaluationDays"/> and of the days an on-demand run may ask for.</summary>
    public const int MaxEvaluationDays = 365;

    /// <summary>
    /// Gaps of up to this many consecutive missing days are bridged by linear interpolation (counted in the evidence).
    /// A longer gap splits the series into segments that are analysed independently (each needs its own warm-up).
    /// </summary>
    public int MaxGapDays { get; set; } = 3;

    /// <summary>Days (ending tomorrow UTC) whose findings a nightly or default on-demand run reconciles.</summary>
    public int EvaluationDays { get; set; } = 30;

    public MlSpikeOptions Spike { get; set; } = new();

    public MlChangePointOptions ChangePoint { get; set; } = new();

    /// <summary>Days of history loaded before the first evaluated day.</summary>
    public int ContextDays => TrainingWindowDays;

    /// <summary>Returns a description of every invalid value; empty when the options are usable.</summary>
    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (TrainingWindowDays is < 14 or > 180)
        {
            errors.Add("Analysis:Ml:TrainingWindowDays must be between 14 and 180.");
        }

        if (MaxGapDays is < 0 or > 14)
        {
            errors.Add("Analysis:Ml:MaxGapDays must be between 0 and 14.");
        }

        if (EvaluationDays is < 1 or > MaxEvaluationDays)
        {
            errors.Add("Analysis:Ml:EvaluationDays must be between 1 and 365 (MaxEvaluationDays).");
        }

        if (Spike.Confidence is <= 50 or >= 100)
        {
            errors.Add("Analysis:Ml:Spike:Confidence must be greater than 50 and less than 100.");
        }

        // The history must be filled by the warm-up, otherwise a finding would depend on where the loaded series starts.
        if (Spike.PValueHistoryLength < 5 || Spike.PValueHistoryLength > TrainingWindowDays)
        {
            errors.Add("Analysis:Ml:Spike:PValueHistoryLength must be at least 5 and at most TrainingWindowDays.");
        }

        if (ChangePoint.Confidence is <= 50 or >= 100)
        {
            errors.Add("Analysis:Ml:ChangePoint:Confidence must be greater than 50 and less than 100.");
        }

        if (ChangePoint.ChangeHistoryLength < 4 || ChangePoint.ChangeHistoryLength > TrainingWindowDays)
        {
            errors.Add("Analysis:Ml:ChangePoint:ChangeHistoryLength must be at least 4 and at most TrainingWindowDays.");
        }

        return errors;
    }
}

public sealed class MlSpikeOptions
{
    /// <summary>ML.NET confidence in percent: the alert fires when the p-value is below <c>1 - confidence/100</c>.</summary>
    public double Confidence { get; set; } = 99.9;

    /// <summary>Number of preceding daily values the p-value is computed against.</summary>
    public int PValueHistoryLength { get; set; } = 21;
}

public sealed class MlChangePointOptions
{
    /// <summary>ML.NET confidence in percent for the martingale test.</summary>
    public double Confidence { get; set; } = 95;

    /// <summary>Size of the sliding window of p-values the martingale is built from.</summary>
    public int ChangeHistoryLength { get; set; } = 7;
}
