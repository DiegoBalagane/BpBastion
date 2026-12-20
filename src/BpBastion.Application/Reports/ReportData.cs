using BpBastion.Domain.Analysis;

namespace BpBastion.Application.Reports;

// Immutable snapshot of everything the doctor report shows (spec 3.5), produced by bp.usp_GetDoctorReportData in one
// round trip. It is health data: it lives in report storage until the PDF is rendered, never in a message or a log.

/// <summary>The whole report input. Values are unrounded; the renderer formats them.</summary>
public sealed record DoctorReportData(
    string DisplayName,
    ReportSummary Summary,
    IReadOnlyList<ReportDay> Days,
    ReportClassCounts Classes,
    IReadOnlyList<ReportAlert> Alerts,
    ReportVariability Variability);

/// <summary>BR-5 thresholds the classification used (user's profile or the domain defaults).</summary>
public sealed record ReportThresholds(
    int NormalSystolicBelow,
    int NormalDiastolicBelow,
    int ElevatedSystolicFrom,
    int ElevatedDiastolicFrom);

/// <summary>
/// Home averages exclude the first day with data (BR-6, <see cref="ExcludedDate"/>); <see cref="IsPreliminary"/>
/// ("wstępne") holds when fewer than 12 readings remain after that exclusion.
/// </summary>
public sealed record ReportSummary(
    DateOnly From,
    DateOnly To,
    int DaysInRange,
    int DaysWithData,
    int SessionCount,
    int ReadingCount,
    DateOnly? ExcludedDate,
    int IncludedReadingCount,
    bool IsPreliminary,
    decimal Completeness,
    decimal? Systolic,
    decimal? Diastolic,
    decimal? Pulse,
    decimal? PulsePressure,
    ReadingClassification? Classification,
    ReportThresholds Thresholds);

public sealed record ReportDay(
    DateOnly Date,
    int ReadingCount,
    int SessionCount,
    decimal Systolic,
    decimal Diastolic,
    decimal? Pulse,
    decimal PulsePressure,
    decimal? MorningSystolic,
    decimal? MorningDiastolic,
    decimal? EveningSystolic,
    decimal? EveningDiastolic,
    bool IsExcluded,
    ReadingClassification Classification);

public sealed record ReportClassCounts(int Normal, int Borderline, int Elevated);

public sealed record ReportAlert(
    string DetectorId,
    AnomalySeverity Severity,
    AlertStatus Status,
    DateOnly WindowFrom,
    DateOnly WindowTo,
    string Explanation);

/// <summary>BR-8: the indices are present only when <see cref="IsSufficient"/> (at least <see cref="MinimumDays"/> days).</summary>
public sealed record ReportVariability(
    int DayCount,
    int MinimumDays,
    bool IsSufficient,
    VariabilityIndicesData? Systolic,
    VariabilityIndicesData? Diastolic);

public sealed record VariabilityIndicesData(decimal Sd, decimal Cv, decimal Arv);
