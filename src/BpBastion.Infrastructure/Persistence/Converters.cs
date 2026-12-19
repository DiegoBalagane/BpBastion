using BpBastion.Domain.Analysis;
using BpBastion.Domain.Common;
using BpBastion.Domain.Measurements;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace BpBastion.Infrastructure.Persistence;

internal sealed class UserIdConverter() : ValueConverter<UserId, Guid>(v => v.Value, v => new UserId(v));

internal sealed class MeasurementDayIdConverter()
    : ValueConverter<MeasurementDayId, Guid>(v => v.Value, v => new MeasurementDayId(v));

internal sealed class ReadingIdConverter() : ValueConverter<ReadingId, Guid>(v => v.Value, v => new ReadingId(v));

/// <summary>Stores instants as UTC <c>datetime2</c> (NFR-I18N) and reads them back with a zero offset.</summary>
internal sealed class UtcInstantConverter()
    : ValueConverter<DateTimeOffset, DateTime>(
        v => v.UtcDateTime,
        v => new DateTimeOffset(DateTime.SpecifyKind(v, DateTimeKind.Utc)));

/// <summary>Rows were validated on write; rehydration trusts the stored value.</summary>
internal sealed class PulseConverter()
    : ValueConverter<Pulse, int>(v => v.BeatsPerMinute, v => Pulse.Create(v).Value);

internal sealed class ReadingNoteConverter()
    : ValueConverter<ReadingNote, string>(v => v.Text, v => ReadingNote.Create(v).Value!);

internal sealed class AlertIdConverter() : ValueConverter<AlertId, Guid>(v => v.Value, v => new AlertId(v));

internal sealed class DetectorIdConverter() : ValueConverter<DetectorId, string>(v => v.Value, v => new DetectorId(v));

/// <summary>Alert evidence is stored as a JSON object of named numbers (spec 3.3).</summary>
internal sealed class EvidenceConverter()
    : ValueConverter<IReadOnlyDictionary<string, decimal>, string>(v => EvidenceJson.Write(v), v => EvidenceJson.Read(v));

internal sealed class EvidenceComparer()
    : ValueComparer<IReadOnlyDictionary<string, decimal>>(
        (a, b) => EvidenceJson.Write(a) == EvidenceJson.Write(b),
        v => EvidenceJson.Write(v).GetHashCode(StringComparison.Ordinal),
        v => EvidenceJson.Read(EvidenceJson.Write(v)));

internal static class EvidenceJson
{
    public static string Write(IReadOnlyDictionary<string, decimal>? evidence) =>
        System.Text.Json.JsonSerializer.Serialize(
            (evidence ?? new Dictionary<string, decimal>()).OrderBy(e => e.Key, StringComparer.Ordinal).ToDictionary());

    public static IReadOnlyDictionary<string, decimal> Read(string json) =>
        System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, decimal>>(json) ?? [];
}

internal sealed class NullableUtcInstantConverter()
    : ValueConverter<DateTimeOffset?, DateTime?>(
        v => v == null ? null : v.Value.UtcDateTime,
        v => v == null ? null : new DateTimeOffset(DateTime.SpecifyKind(v.Value, DateTimeKind.Utc)));
