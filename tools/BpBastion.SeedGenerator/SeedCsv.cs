using System.Globalization;
using System.Text;
using BpBastion.Domain.Measurements;

namespace BpBastion.SeedGenerator;

/// <summary>Canonical text form of a series: culture-invariant, LF line endings, no BOM concerns (caller writes UTF-8).</summary>
public static class SeedCsv
{
    public const string Header = "date,slot,time,systolic,diastolic,pulse";

    public static string Format(IEnumerable<SeedReading> readings)
    {
        ArgumentNullException.ThrowIfNull(readings);

        var text = new StringBuilder(Header).Append('\n');
        foreach (var r in readings)
        {
            text.Append(r.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).Append(',')
                .Append(r.Slot == Slot.Morning ? "morning" : "evening").Append(',')
                .Append(r.LocalTime.ToString("HH:mm", CultureInfo.InvariantCulture)).Append(',')
                .Append(r.Systolic.ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(r.Diastolic.ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(r.Pulse.ToString(CultureInfo.InvariantCulture)).Append('\n');
        }

        return text.ToString();
    }
}
