using System.Text.Json;
using System.Text.Json.Serialization;
using BpBastion.Domain.Measurements;

namespace BpBastion.Api.Http;

/// <summary>Serializes <see cref="ReadingId"/> as a plain GUID string instead of <c>{"value": ...}</c>.</summary>
internal sealed class ReadingIdJsonConverter : JsonConverter<ReadingId>
{
    public override ReadingId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        reader.TokenType == JsonTokenType.String && reader.TryGetGuid(out var value)
            ? new ReadingId(value)
            : throw new JsonException("Expected a GUID string.");

    public override void Write(Utf8JsonWriter writer, ReadingId value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.Value);
}
