using System.Text.Json;
using System.Text.Json.Serialization;

namespace BpBastion.Application.Reports;

/// <summary>Serializer settings of the report data snapshot (stored between the collect and the render step).</summary>
internal static class ReportJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
        WriteIndented = false,
    };
}
