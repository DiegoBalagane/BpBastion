using BpBastion.Application.Reports;
using BpBastion.Domain.Analysis;

namespace BpBastion.MessagingTests.Support;

/// <summary>Fixed report input with recognisable values.</summary>
internal static class SampleReport
{
    public static DoctorReportData Create(
        DateOnly from, DateOnly to, bool preliminary = false, string displayName = "Jan Testowy", int dayCount = 3)
    {
        var days = Enumerable.Range(0, dayCount)
            .Select(i => new ReportDay(
                from.AddDays(i), 2, 1, 131m + i, 83m, 66m, 48m + i, 131m + i, 83m, null, null, i == 0,
                ReadingClassification.Borderline))
            .ToList();
        var summary = new ReportSummary(
            from, to, to.DayNumber - from.DayNumber + 1, dayCount, dayCount, dayCount * 2, from,
            preliminary ? 4 : 24, preliminary, 0.25m, 132.5m, 83m, 66m, 49.5m, ReadingClassification.Borderline,
            new ReportThresholds(130, 80, 135, 85));
        return new DoctorReportData(
            displayName, summary, days, new ReportClassCounts(0, dayCount, 0), [],
            new ReportVariability(dayCount, 7, false, null, null));
    }
}
