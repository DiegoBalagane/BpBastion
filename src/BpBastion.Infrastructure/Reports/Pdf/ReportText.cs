using System.Globalization;
using BpBastion.Application.Notifications;
using BpBastion.Domain.Analysis;

namespace BpBastion.Infrastructure.Reports.Pdf;

/// <summary>Polish wording and number/date formatting of the report. Culture-independent (decimal comma, ISO dates).</summary>
internal static class ReportText
{
    /// <summary>Mandatory disclaimer (spec 1), verbatim, printed in every page footer.</summary>
    public const string Disclaimer = AlertEmailTemplate.Disclaimer;

    public const string Preliminary = "wstępne";

    private static readonly NumberFormatInfo Polish = new() { NumberDecimalSeparator = "," };

    public static string Num(decimal? value, int decimals = 1) =>
        value is { } v ? v.ToString("F" + decimals, Polish) : "–";

    public static string Pair(decimal? systolic, decimal? diastolic) =>
        systolic is null || diastolic is null ? "–" : $"{Num(systolic)}/{Num(diastolic)}";

    public static string Percent(decimal fraction) => (fraction * 100).ToString("F0", Polish) + "%";

    public static string Date(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static string ShortDate(DateOnly d) => d.ToString("dd.MM", CultureInfo.InvariantCulture);

    public static string Period(DateOnly from, DateOnly to) => from == to ? Date(from) : $"{Date(from)} – {Date(to)}";

    /// <summary>Neutral labels (BR-5): no diagnostic wording.</summary>
    public static string Class(ReadingClassification c) => c switch
    {
        ReadingClassification.Normal => "poniżej progów",
        ReadingClassification.Borderline => "pośrednie",
        ReadingClassification.Elevated => "podwyższone",
        _ => c.ToString(),
    };

    public static string Detector(string detectorId) => detectorId switch
    {
        "critical-threshold" => "Wartość krytyczna",
        "elevated-streak" => "Seria podwyższonych pomiarów",
        "jump-vs-baseline" => "Skok względem własnej normy",
        "missing-slot" => "Brak pomiaru w terminie",
        "mlnet-spike" => "Nagły skok (ML)",
        "mlnet-changepoint" => "Trwała zmiana poziomu (ML)",
        _ => detectorId,
    };

    public static string Severity(AnomalySeverity s) => s switch
    {
        AnomalySeverity.Critical => "Alarm",
        AnomalySeverity.Warning => "Ostrzeżenie",
        _ => "Informacja",
    };

    public static string Status(AlertStatus s) => s == AlertStatus.Acknowledged ? "potwierdzony" : "niepotwierdzony";

    public static string DaysWord(int n) => n == 1 ? "dzień" : "dni";
}
