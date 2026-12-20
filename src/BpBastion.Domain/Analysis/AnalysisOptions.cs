namespace BpBastion.Domain.Analysis;

/// <summary>Parameters of the synchronous rule detectors (spec 3.3). Bound from the <c>Analysis</c> section.</summary>
public sealed class AnalysisOptions
{
    public const string SectionName = "Analysis";

    public ElevatedStreakOptions ElevatedStreak { get; set; } = new();

    public JumpVsBaselineOptions JumpVsBaseline { get; set; } = new();

    /// <summary>ML.NET detectors of the nightly batch and the on-demand run (spec 5.4.D); not part of <see cref="ContextDays"/>.</summary>
    public MlDetectionOptions Ml { get; set; } = new();

    /// <summary>
    /// Days of history loaded before the first evaluated session (and, symmetrically, days after a changed one that
    /// are re-evaluated): enough for the jump baseline and for the streak's preceding session.
    /// </summary>
    public int ContextDays => Math.Max(JumpVsBaseline.BaselineDays, (ElevatedStreak.Length / 2) + 2);

    /// <summary>Returns a description of every invalid value; empty when the options are usable.</summary>
    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (ElevatedStreak.Length is < 2 or > 20)
        {
            errors.Add("Analysis:ElevatedStreak:Length must be between 2 and 20.");
        }

        if (JumpVsBaseline.BaselineDays is < 7 or > 60)
        {
            errors.Add("Analysis:JumpVsBaseline:BaselineDays must be between 7 and 60.");
        }

        if (JumpVsBaseline.MinimumSessions < 3 || JumpVsBaseline.MinimumSessions > JumpVsBaseline.BaselineDays * 2)
        {
            errors.Add("Analysis:JumpVsBaseline:MinimumSessions must be at least 3 and at most twice the baseline days.");
        }

        if (JumpVsBaseline.ZScoreThreshold is <= 0 or > 10)
        {
            errors.Add("Analysis:JumpVsBaseline:ZScoreThreshold must be greater than 0 and at most 10.");
        }

        if (JumpVsBaseline.MinimumStandardDeviation is <= 0 or > 20)
        {
            errors.Add("Analysis:JumpVsBaseline:MinimumStandardDeviation must be greater than 0 and at most 20.");
        }

        if (JumpVsBaseline.MinimumAbsoluteDeviation is < 0 or > 100)
        {
            errors.Add("Analysis:JumpVsBaseline:MinimumAbsoluteDeviation must be between 0 and 100.");
        }

        errors.AddRange(Ml.Validate());
        return errors;
    }
}

public sealed class ElevatedStreakOptions
{
    /// <summary>N consecutive Elevated sessions that raise the alert (default 3).</summary>
    public int Length { get; set; } = 3;
}

public sealed class JumpVsBaselineOptions
{
    /// <summary>Rolling window (days before the session) the baseline is taken from (spec: 14).</summary>
    public int BaselineDays { get; set; } = 14;

    /// <summary>BR-9 minimum: fewer baseline sessions than this means insufficient data (spec: 7).</summary>
    public int MinimumSessions { get; set; } = 7;

    /// <summary>|z| from which a session is flagged (spec: 2.5).</summary>
    public decimal ZScoreThreshold { get; set; } = 2.5m;

    /// <summary>
    /// Floor for the baseline standard deviation in mmHg, so a near-constant baseline cannot turn a few mmHg
    /// into a huge z-score.
    /// </summary>
    public decimal MinimumStandardDeviation { get; set; } = 2m;

    /// <summary>
    /// A session is flagged only when it also differs from the baseline mean by at least this many mmHg, so a
    /// statistically unusual but clinically small deviation on a calm series raises no alert (0 disables).
    /// </summary>
    public decimal MinimumAbsoluteDeviation { get; set; } = 15m;
}
