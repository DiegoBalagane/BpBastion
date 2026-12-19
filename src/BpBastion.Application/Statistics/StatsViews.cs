using BpBastion.Domain.Analysis;
using BpBastion.Domain.Measurements;

namespace BpBastion.Application.Statistics;

// Read models for the chart-ready history and statistics endpoints (spec 5.8). Plain records: no entity leaks.
// Averages are exact means rounded to two decimals at the read boundary (display precision, ADR 0014).

/// <summary>US-3: one point per session plus one point per measured day carrying the rolling 7-day average.</summary>
public sealed record HistoryView(
    DateOnly From,
    DateOnly To,
    IReadOnlyList<SessionPoint> Sessions,
    IReadOnlyList<DayPoint> Days);

public sealed record SessionPoint(
    DateOnly Date,
    Slot Slot,
    int ReadingCount,
    decimal Systolic,
    decimal Diastolic,
    decimal? Pulse,
    decimal PulsePressure);

/// <summary>
/// Daily mean plus the rolling average over the last 7 MEASURED days up to and including this day (ADR 0012).
/// <see cref="RollingSpanDays"/> is the calendar span of that frame, so gaps stay visible. The frame may reach
/// before the requested range.
/// </summary>
public sealed record DayPoint(
    DateOnly Date,
    decimal Systolic,
    decimal Diastolic,
    int RollingDayCount,
    int RollingSpanDays,
    decimal RollingSystolic,
    decimal RollingDiastolic);

public sealed record StatsSummaryView(
    DateOnly From,
    DateOnly To,
    RangeStatsView Range,
    HomeAverageView Last7Days,
    HomeAverageView Last30Days,
    ClassDistributionView Classes,
    PercentilesView Percentiles);

/// <summary>Descriptive statistics of every reading in the requested range (no first-day exclusion).</summary>
public sealed record RangeStatsView(
    int DaysWithData,
    int SessionCount,
    int ReadingCount,
    decimal? Systolic,
    decimal? Diastolic,
    decimal? Pulse,
    decimal? PulsePressure,
    int DaysWithBothSlots,
    decimal? MorningEveningSystolicDiff,
    decimal? MorningEveningDiastolicDiff);

/// <summary>
/// Home average of the window of <see cref="WindowStart"/>..<see cref="WindowEnd"/> (BR-5, BR-6): the first day
/// with data is excluded. Averages and class are null when nothing is left after the exclusion.
/// <see cref="Completeness"/> counts at most 2 readings per session over the whole window, divided by 4 per day.
/// </summary>
public sealed record HomeAverageView(
    DateOnly WindowStart,
    DateOnly WindowEnd,
    DateOnly? ExcludedDate,
    int DaysWithData,
    int ReadingCount,
    int IncludedReadingCount,
    decimal Completeness,
    bool IsPreliminary,
    decimal? Systolic,
    decimal? Diastolic,
    decimal? Pulse,
    decimal? PulsePressure,
    ReadingClassification? Classification);

/// <summary>BR-5 class of each daily mean in the range (days with data).</summary>
public sealed record ClassDistributionView(int Normal, int Borderline, int Elevated);

/// <summary>P10/P50/P90 of session values in the range; all null when the range has no data.</summary>
public sealed record PercentilesView(
    int SessionCount,
    PercentileTriple? Systolic,
    PercentileTriple? Diastolic);

public sealed record PercentileTriple(decimal P10, decimal P50, decimal P90);

public enum VariabilityStatus
{
    Ok = 1,
    InsufficientData = 2,
}

/// <summary>
/// BR-8: with fewer than <see cref="MinimumDays"/> days of data <see cref="Status"/> is
/// <see cref="VariabilityStatus.InsufficientData"/>, the indices are null and <see cref="MissingDays"/> says
/// how many more days with data are required.
/// </summary>
public sealed record VariabilityView(
    DateOnly From,
    DateOnly To,
    VariabilityStatus Status,
    int DaysWithData,
    int MinimumDays,
    int MissingDays,
    VariabilityIndices? Systolic,
    VariabilityIndices? Diastolic);

public sealed record VariabilityIndices(decimal Sd, decimal Cv, decimal Arv);
