namespace BpBastion.Domain.Analysis;

/// <summary>One calendar day of a series; <see cref="Interpolated"/> days hold no measurement.</summary>
public readonly record struct DailyPoint(DateOnly Date, double Systolic, bool Interpolated);

/// <summary>An evenly spaced run of days with no gap longer than the limit; gaps inside it are interpolated.</summary>
public sealed class DailySegment
{
    internal DailySegment(IReadOnlyList<DailyPoint> points)
    {
        Points = points;
        MeasuredDays = points.Count(p => !p.Interpolated);
        InterpolatedDays = points.Count - MeasuredDays;
    }

    public IReadOnlyList<DailyPoint> Points { get; }

    /// <summary>Days with at least one reading.</summary>
    public int MeasuredDays { get; }

    public int InterpolatedDays { get; }
}

/// <summary>
/// The evenly spaced daily mean systolic series the ML.NET detectors work on. The day value is the mean of all
/// readings of the day, the same definition as <c>bp.vw_DailyStats</c> (ADR 0004).
/// Gap policy (ADR 0025): a gap of at most <c>maxGapDays</c> consecutive missing days is bridged with linear
/// interpolation between its neighbours and every interpolated point is flagged and counted; a longer gap splits the
/// series into segments that are analysed independently, because the level after a long pause says nothing about the
/// level before it. Nothing is interpolated silently: callers put the counts into the alert evidence and never raise a
/// finding on an interpolated day.
/// </summary>
public static class DailyMeanSeries
{
    public static IReadOnlyList<DailySegment> Build(IReadOnlyList<SessionSnapshot> sessions, int maxGapDays)
    {
        ArgumentNullException.ThrowIfNull(sessions);
        ArgumentOutOfRangeException.ThrowIfNegative(maxGapDays);

        var days = sessions
            .GroupBy(s => s.LocalDate)
            .OrderBy(g => g.Key)
            .Select(g => (Date: g.Key, Mean: MeanSystolic(g)))
            .ToList();

        var segments = new List<DailySegment>();
        var points = new List<DailyPoint>();
        for (var i = 0; i < days.Count; i++)
        {
            if (i > 0)
            {
                var previous = days[i - 1];
                var span = days[i].Date.DayNumber - previous.Date.DayNumber;
                if (span - 1 > maxGapDays)
                {
                    segments.Add(new DailySegment(points));
                    points = [];
                }
                else
                {
                    for (var step = 1; step < span; step++)
                    {
                        var value = previous.Mean + ((days[i].Mean - previous.Mean) * step / span);
                        points.Add(new DailyPoint(previous.Date.AddDays(step), value, Interpolated: true));
                    }
                }
            }

            points.Add(new DailyPoint(days[i].Date, days[i].Mean, Interpolated: false));
        }

        if (points.Count > 0)
        {
            segments.Add(new DailySegment(points));
        }

        return segments;
    }

    private static double MeanSystolic(IEnumerable<SessionSnapshot> day)
    {
        long sum = 0;
        var count = 0;
        foreach (var reading in day.SelectMany(s => s.Readings))
        {
            sum += reading.Systolic;
            count++;
        }

        return (double)sum / count;
    }
}
