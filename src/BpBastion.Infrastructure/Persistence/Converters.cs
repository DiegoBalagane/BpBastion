using BpBastion.Domain.Common;
using BpBastion.Domain.Measurements;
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
