using System.Text.RegularExpressions;
using Serilog.Events;

namespace BpBastion.Infrastructure.Observability;

/// <summary>
/// Last line of defence against health data and secrets in logs (NFR-PRIV). The log statements of this code base only
/// carry ids and counts; this class makes that hold even when a future statement, a framework or an exception message
/// does not. Fail closed: an object that is not a known simple type is replaced by its type name, a property with a
/// sensitive name is masked wherever it sits in a structure, and strings are scrubbed for e-mail addresses, tokens,
/// connection-string secrets and blood-pressure pairs.
/// </summary>
internal static partial class LogRedactor
{
    public const string Mask = "[REDACTED]";

    private static readonly HashSet<string> SensitiveNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "systolic", "diastolic", "pulse", "note", "notes", "bloodpressure", "readings", "values", "evidence",
        "email", "emailaddress", "displayname", "password", "currentpassword", "newpassword", "passwordhash",
        "token", "accesstoken", "refreshtoken", "authorization", "cookie", "secret", "signingkey", "apikey", "connectionstring",
    };

    public static bool IsSensitiveName(string name) => SensitiveNames.Contains(name);

    public static LogEventPropertyValue Scrub(LogEventPropertyValue value) => value switch
    {
        ScalarValue scalar => ScrubScalar(scalar),
        SequenceValue sequence => new SequenceValue(sequence.Elements.Select(Scrub)),
        StructureValue structure => new StructureValue(
            structure.Properties.Select(p => new LogEventProperty(p.Name, IsSensitiveName(p.Name) ? new ScalarValue(Mask) : Scrub(p.Value))),
            structure.TypeTag),
        DictionaryValue dictionary => new DictionaryValue(dictionary.Elements.Select(pair => new KeyValuePair<ScalarValue, LogEventPropertyValue>(
            pair.Key,
            pair.Key.Value is string key && IsSensitiveName(key) ? new ScalarValue(Mask) : Scrub(pair.Value)))),
        _ => new ScalarValue(Mask),
    };

    public static string ScrubText(string text)
    {
        if (text.Length == 0)
        {
            return text;
        }

        // Serilog turns an object it was not asked to destructure into its ToString() at capture time, so a record or
        // an anonymous type reaches this point as text ("Name { A = 1, B = 2 }") and is masked as text.
        text = ObjectTextPattern().Replace(text, m => m.Groups[1].Success ? "[REDACTED:" + m.Groups[1].Value + "]" : Mask);
        text = EmailPattern().Replace(text, Mask);
        text = JwtPattern().Replace(text, Mask);
        text = BearerPattern().Replace(text, "Bearer " + Mask);
        text = SensitivePairPattern().Replace(text, m => m.Groups[1].Value + "=" + Mask);
        return BloodPressurePattern().Replace(text, Mask);
    }

    private static ScalarValue ScrubScalar(ScalarValue scalar) => scalar.Value switch
    {
        null => scalar,
        string text => ScrubIfChanged(scalar, text),
        _ when IsSimple(scalar.Value.GetType()) => scalar,
        var other => new ScalarValue("[REDACTED:" + other.GetType().Name + "]"),
    };

    private static ScalarValue ScrubIfChanged(ScalarValue scalar, string text)
    {
        var scrubbed = ScrubText(text);
        return ReferenceEquals(scrubbed, text) || scrubbed == text ? scalar : new ScalarValue(scrubbed);
    }

    // Types that cannot carry a health value by themselves. Everything else (commands, DTOs, records with a
    // generated ToString) is masked, because their text form would print every member.
    private static bool IsSimple(Type type) =>
        type.IsPrimitive
        || type.IsEnum
        || type == typeof(decimal)
        || type == typeof(Guid)
        || type == typeof(DateTime)
        || type == typeof(DateTimeOffset)
        || type == typeof(DateOnly)
        || type == typeof(TimeOnly)
        || type == typeof(TimeSpan)
        || type == typeof(Uri);

    [GeneratedRegex(@"[A-Za-z0-9._%+\-]+@[A-Za-z0-9.\-]+\.[A-Za-z]{2,}")]
    private static partial Regex EmailPattern();

    [GeneratedRegex(@"eyJ[A-Za-z0-9_\-]+\.[A-Za-z0-9_\-]+\.[A-Za-z0-9_\-]*")]
    private static partial Regex JwtPattern();

    [GeneratedRegex(@"Bearer\s+[A-Za-z0-9._~+/\-]+=*", RegexOptions.IgnoreCase)]
    private static partial Regex BearerPattern();

    // `Systolic = 187`, `password=...`, `"note":"text"`: a sensitive name followed by = or : and its value.
    [GeneratedRegex(
        """
        "?\b(systolic|diastolic|pulse|notes?|evidence|email|displayname|password|pwd|passwordhash|token|accesstoken|refreshtoken|authorization|secret|signingkey|apikey|connectionstring)\b"?\s*[=:]\s*("[^"]*"|[^,;}\]\r\n]+)
        """,
        RegexOptions.IgnoreCase)]
    private static partial Regex SensitivePairPattern();

    // `TypeName { A = 1, B = x }` or `{ A = 1 }`: the text form of a record or an anonymous type.
    [GeneratedRegex(@"(?:\b([A-Z][A-Za-z0-9_]*)\s)?\{ [^{}]*= [^{}]* \}")]
    private static partial Regex ObjectTextPattern();

    // "120/80", "120 / 80": two to three digits either side of a slash.
    [GeneratedRegex(@"\b\d{2,3}\s*/\s*\d{2,3}\b")]
    private static partial Regex BloodPressurePattern();
}
