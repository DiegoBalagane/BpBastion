using System.Globalization;
using BpBastion.Domain.Measurements;

namespace BpBastion.Domain.Analysis;

/// <summary>
/// Polish one-sentence explanation templates (spec 3.3). Culture-independent on purpose: dates are ISO, the decimal
/// separator is a comma, so output does not depend on the host's ICU data. Texts carry thresholds and scores, never
/// the measured values (those are in the alert evidence).
/// </summary>
internal static class AnomalyTemplates
{
    private static readonly NumberFormatInfo Polish = new() { NumberDecimalSeparator = "," };

    public static string Critical(DateOnly date, Slot slot, int criticalSystolic, int criticalDiastolic) =>
        $"Pomiar z {Date(date)} ({SlotName(slot)}) osiągnął wartość alarmową (SBP ≥ {Int(criticalSystolic)} lub "
        + $"DBP ≥ {Int(criticalDiastolic)} mmHg) – skontaktuj się z lekarzem; przy objawach "
        + "(ból w klatce, duszność, zaburzenia mowy/widzenia) wezwij pomoc 112.";

    public static string ElevatedStreak(int length, DateOnly from, DateOnly to, int elevatedSystolic, int elevatedDiastolic)
    {
        var (sessions, verb) = IsFewForm(length) ? ("sesje", "miały") : ("sesji", "miało");
        return $"{Int(length)} {sessions} pomiarowe z rzędu ({Date(from)} – {Date(to)}) {verb} średnią w klasie podwyższonej "
            + $"(SBP ≥ {Int(elevatedSystolic)} lub DBP ≥ {Int(elevatedDiastolic)} mmHg); jeśli to się utrzymuje, omów wyniki z lekarzem.";
    }

    public static string Jump(DateOnly date, Slot slot, decimal z, int baselineDays, decimal threshold)
    {
        var direction = z >= 0 ? "wyższe" : "niższe";
        return $"Skurczowe ciśnienie sesji z {Date(date)} ({SlotName(slot)}) jest o {Number(Math.Abs(z))} odchylenia standardowego "
            + $"{direction} od średniej z ostatnich {Int(baselineDays)} dni (próg ±{Number(threshold)}).";
    }

    public static string SlotName(Slot slot) => slot == Slot.Morning ? "sesja poranna" : "sesja wieczorna";

    public static string SlotKey(Slot slot) => slot == Slot.Morning ? "morning" : "evening";

    /// <summary>Polish plural: 2–4 (but not 12–14) take the "few" form.</summary>
    private static bool IsFewForm(int n) => n % 10 is >= 2 and <= 4 && n % 100 is < 12 or > 14;

    private static string Date(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string Int(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static string Number(decimal value) => value.ToString("0.0", Polish);
}
