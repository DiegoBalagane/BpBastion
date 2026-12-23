using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using BpBastion.MessagingTests.Support;
using Serilog.Events;

namespace BpBastion.MessagingTests.Infrastructure;

/// <summary>NFR-SEC: a full run through both processes leaves no health value, note, token or address in any log event.</summary>
[Collection(MessagingSuite.Name)]
public sealed partial class LogSafetyTests(Containers containers)
{
    private const int Systolic = 197;
    private const int Diastolic = 113;
    private const string Note = "zzqx-private-note-after-coffee";
    private const string DisplayName = "Zzqx Distinctive-Name";

    [Fact]
    public async Task RecordAlertReportAndDownload_LogNoHealthDataNotesTokensOrAddresses()
    {
        var settings = new HostSettings(containers);
        var logs = new LogCapture();
        var send = new SendSwitch();
        await using var api = new ApiHost(settings, logs);
        await using var worker = await new WorkerHost(settings, logs, send).StartAsync();
        var user = await api.RegisterAsync(DisplayName);

        // A delivery failure on the way, so the exception paths log too.
        send.Failing = true;
        await user.RecordCriticalReadingAsync(Systolic, Diastolic, Note);
        await Poll.UntilAsync(() => send.Attempts.Any(a => a.Subject.Contains(Mail.AlertMarker, StringComparison.Ordinal)), "a failed delivery");
        send.Failing = false;
        await Poll.UntilAsync(async () => (await containers.Mail.AlertsToAsync(user.Email)).Count >= 1, "the alert e-mail");

        var date = DateTime.UtcNow.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        using var requested = await user.Client.PostAsJsonAsync("/api/reports", new { from = date, to = date });
        requested.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        var id = (await requested.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        await Poll.UntilAsync(
            async () => (await user.Client.GetFromJsonAsync<JsonElement>(new Uri($"/api/reports/{id}", UriKind.Relative)))
                .GetProperty("status").GetString() == "completed",
            "the report completed");
        using var pdf = await user.Client.GetAsync(new Uri($"/api/reports/{id}/download", UriKind.Relative));
        pdf.StatusCode.ShouldBe(HttpStatusCode.OK);

        string[] secrets =
        [
            user.Email, user.AccessToken, user.RefreshToken, ApiHost.Password, settings.SigningKey,
            Containers.RabbitPassword, Note, DisplayName,
        ];
        foreach (var (stream, events) in new[] { ("as written", logs.Raw), ("after redaction", logs.Redacted) })
        {
            var texts = events.ToArray().Select(Flatten).ToList();
            texts.ShouldContain(t => t.Contains(id.ToString(), StringComparison.OrdinalIgnoreCase), $"the run is not captured ({stream})");
            foreach (var text in texts)
            {
                foreach (var secret in secrets)
                {
                    text.ShouldNotContain(secret, Case.Insensitive, stream);
                }

                HealthValue().IsMatch(Identifiers().Replace(text, "#")).ShouldBeFalse($"{stream}: {text}");
            }
        }
    }

    /// <summary>Message template, every property and the exception, as one string.</summary>
    private static string Flatten(LogEvent e) =>
        string.Join(' ', new[] { e.RenderMessage(System.Globalization.CultureInfo.InvariantCulture), e.Exception?.ToString() ?? string.Empty }
            .Concat(e.Properties.Select(p => $"{p.Key}={p.Value}")));

    // GUIDs, trace ids, clock times and decimal durations can contain the digits by chance.
    [GeneratedRegex(@"[0-9a-fA-F]{8}-?[0-9a-fA-F]{4}-?[0-9a-fA-F]{4}-?[0-9a-fA-F]{4}-?[0-9a-fA-F]{12}|\b[0-9a-f]{16,32}\b|\d{2}:\d{2}:\d{2}(\.\d+)?|\d+\.\d{3,}")]
    private static partial Regex Identifiers();

    [GeneratedRegex(@"(?<![\w-])(197|113)(?![\w-])")]
    private static partial Regex HealthValue();
}
