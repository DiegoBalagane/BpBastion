using Serilog.Core;
using Serilog.Events;
using Serilog.Parsing;

namespace BpBastion.Infrastructure.Observability;

/// <summary>
/// Wraps the real sinks (console, OTLP): every event is rebuilt with scrubbed message text and property values, and
/// its exception is replaced by type, scrubbed message and the stack frames (frames hold no argument values). A
/// failure while scrubbing drops the event's properties instead of letting the original through.
/// </summary>
internal sealed class RedactingSink(Logger inner) : ILogEventSink, IDisposable
{
    private const int MaxMessageLength = 500;
    private const int MaxStackLength = 4000;

    private static readonly MessageTemplateParser Parser = new();

    public void Emit(LogEvent logEvent)
    {
        ArgumentNullException.ThrowIfNull(logEvent);
        inner.Write(Redact(logEvent));
    }

    public void Dispose() => inner.Dispose();

    internal static LogEvent Redact(LogEvent source)
    {
        try
        {
            var properties = new List<LogEventProperty>(source.Properties.Count + 3);
            foreach (var (name, value) in source.Properties)
            {
                properties.Add(new LogEventProperty(name, LogRedactor.IsSensitiveName(name) ? new ScalarValue(LogRedactor.Mask) : LogRedactor.Scrub(value)));
            }

            if (source.Exception is { } exception)
            {
                properties.Add(new LogEventProperty("ExceptionType", new ScalarValue(exception.GetType().FullName)));
                properties.Add(new LogEventProperty("ExceptionMessage", new ScalarValue(Truncate(LogRedactor.ScrubText(exception.Message), MaxMessageLength))));
                if (exception.StackTrace is { } stack)
                {
                    properties.Add(new LogEventProperty("ExceptionStack", new ScalarValue(Truncate(LogRedactor.ScrubText(stack), MaxStackLength))));
                }
            }

            var text = source.MessageTemplate.Text;
            var scrubbedText = LogRedactor.ScrubText(text);
            var template = scrubbedText == text ? source.MessageTemplate : Parser.Parse(scrubbedText);

            return new LogEvent(source.Timestamp, source.Level, exception: null, template, properties, source.TraceId ?? default, source.SpanId ?? default);
        }
        catch (Exception)
        {
            return new LogEvent(
                source.Timestamp,
                source.Level,
                exception: null,
                Parser.Parse("Log event dropped by the redaction safeguard."),
                [],
                source.TraceId ?? default,
                source.SpanId ?? default);
        }
    }

    private static string Truncate(string value, int max) => value.Length <= max ? value : value[..max];
}
