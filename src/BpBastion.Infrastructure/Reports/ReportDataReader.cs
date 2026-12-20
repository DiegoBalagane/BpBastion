using BpBastion.Application.Reports;
using BpBastion.Domain.Analysis;
using BpBastion.Domain.Common;
using BpBastion.Infrastructure.Persistence.Reads;
using Dapper;

namespace BpBastion.Infrastructure.Reports;

/// <summary>
/// Reads the report input in ONE round trip: a single batch with the owner's display name and
/// <c>bp.usp_GetDoctorReportData</c> (five result sets), consumed with <c>QueryMultiple</c> (ADR 0023). Parameterized;
/// the procedure filters every set by the user id.
/// </summary>
internal sealed class ReportDataReader(IReadConnectionFactory connections) : IReportDataReader
{
    private const int CommandTimeoutSeconds = 60;

    private const string Sql = """
        SET NOCOUNT ON;
        SELECT u.DisplayName FROM auth.[User] AS u WHERE u.Id = @UserId;
        EXEC bp.usp_GetDoctorReportData @UserId = @UserId, @From = @From, @To = @To;
        """;

    public async Task<DoctorReportData?> ReadAsync(UserId userId, DateOnly rangeStart, DateOnly rangeEnd, CancellationToken cancellationToken)
    {
        var connection = await connections.OpenAsync(cancellationToken);
        var command = new CommandDefinition(
            Sql,
            new { UserId = userId.Value, From = rangeStart.ToDateTime(TimeOnly.MinValue), To = rangeEnd.ToDateTime(TimeOnly.MinValue) },
            commandTimeout: CommandTimeoutSeconds,
            cancellationToken: cancellationToken);

        using var grid = await connection.QueryMultipleAsync(command);
        var name = await grid.ReadSingleOrDefaultAsync<string>();
        var summary = await grid.ReadSingleAsync<SummaryRow>();
        var days = (await grid.ReadAsync<DayRow>()).Select(d => d.ToModel()).ToList();
        var classes = await grid.ReadSingleAsync<ClassRow>();
        var alerts = (await grid.ReadAsync<AlertRow>()).Select(a => a.ToModel()).ToList();
        var variability = await grid.ReadSingleAsync<VariabilityRow>();

        return name is null
            ? null
            : new DoctorReportData(name, summary.ToModel(), days, new ReportClassCounts(classes.Normal, classes.Borderline, classes.Elevated), alerts, variability.ToModel());
    }

    private static DateOnly D(DateTime value) => DateOnly.FromDateTime(value);

    // Dapper materialises these by column name.
    private sealed class SummaryRow
    {
        public DateTime RangeFrom { get; set; }

        public DateTime RangeTo { get; set; }

        public int DaysInRange { get; set; }

        public int DaysWithData { get; set; }

        public int SessionCount { get; set; }

        public int ReadingCount { get; set; }

        public DateTime? ExcludedDate { get; set; }

        public int IncludedReadingCount { get; set; }

        public bool IsPreliminary { get; set; }

        public decimal Completeness { get; set; }

        public decimal? Systolic { get; set; }

        public decimal? Diastolic { get; set; }

        public decimal? Pulse { get; set; }

        public decimal? PulsePressure { get; set; }

        public string? Classification { get; set; }

        public int NormalSystolicBelow { get; set; }

        public int NormalDiastolicBelow { get; set; }

        public int ElevatedSystolicFrom { get; set; }

        public int ElevatedDiastolicFrom { get; set; }

        public ReportSummary ToModel() => new(
            D(RangeFrom), D(RangeTo), DaysInRange, DaysWithData, SessionCount, ReadingCount,
            ExcludedDate is { } e ? D(e) : null, IncludedReadingCount, IsPreliminary, Completeness,
            Systolic, Diastolic, Pulse, PulsePressure,
            Classification is null ? null : Enum.Parse<ReadingClassification>(Classification),
            new ReportThresholds(NormalSystolicBelow, NormalDiastolicBelow, ElevatedSystolicFrom, ElevatedDiastolicFrom));
    }

    private sealed class DayRow
    {
        public DateTime LocalDate { get; set; }

        public int ReadingCount { get; set; }

        public int SessionCount { get; set; }

        public decimal Systolic { get; set; }

        public decimal Diastolic { get; set; }

        public decimal? Pulse { get; set; }

        public decimal PulsePressure { get; set; }

        public decimal? MorningSystolic { get; set; }

        public decimal? MorningDiastolic { get; set; }

        public decimal? EveningSystolic { get; set; }

        public decimal? EveningDiastolic { get; set; }

        public bool IsExcluded { get; set; }

        public string Classification { get; set; } = string.Empty;

        public ReportDay ToModel() => new(
            D(LocalDate), ReadingCount, SessionCount, Systolic, Diastolic, Pulse, PulsePressure,
            MorningSystolic, MorningDiastolic, EveningSystolic, EveningDiastolic, IsExcluded,
            Enum.Parse<ReadingClassification>(Classification));
    }

    private sealed class ClassRow
    {
        public int Normal { get; set; }

        public int Borderline { get; set; }

        public int Elevated { get; set; }
    }

    private sealed class AlertRow
    {
        public string DetectorId { get; set; } = string.Empty;

        public byte Severity { get; set; }

        public byte Status { get; set; }

        public DateTime WindowFrom { get; set; }

        public DateTime WindowTo { get; set; }

        public string Explanation { get; set; } = string.Empty;

        public ReportAlert ToModel() => new(DetectorId, (AnomalySeverity)Severity, (AlertStatus)Status, D(WindowFrom), D(WindowTo), Explanation);
    }

    private sealed class VariabilityRow
    {
        public int DayCount { get; set; }

        public int MinimumDays { get; set; }

        public string Status { get; set; } = string.Empty;

        public double? SystolicSd { get; set; }

        public double? SystolicCv { get; set; }

        public double? SystolicArv { get; set; }

        public double? DiastolicSd { get; set; }

        public double? DiastolicCv { get; set; }

        public double? DiastolicArv { get; set; }

        public ReportVariability ToModel()
        {
            var ok = string.Equals(Status, "Ok", StringComparison.Ordinal);
            return new ReportVariability(
                DayCount,
                MinimumDays,
                ok,
                ok ? new VariabilityIndicesData((decimal)SystolicSd!.Value, (decimal)SystolicCv!.Value, (decimal)SystolicArv!.Value) : null,
                ok ? new VariabilityIndicesData((decimal)DiastolicSd!.Value, (decimal)DiastolicCv!.Value, (decimal)DiastolicArv!.Value) : null);
        }
    }
}
