using System.Net.Http.Json;
using System.Text.Json;

namespace BpBastion.MessagingTests.Support;

internal sealed record Mail(string Id, string To, string Subject, int Attachments)
{
    /// <summary>Part of the subject of a critical alert e-mail.</summary>
    public const string AlertMarker = "ALARM";
}

/// <summary>Mailpit HTTP API: what actually left over SMTP.</summary>
internal sealed class Mailpit(Uri baseAddress) : IDisposable
{
    private readonly HttpClient _http = new() { BaseAddress = baseAddress };

    public async Task<IReadOnlyList<Mail>> ToAsync(string address)
    {
        var json = await _http.GetFromJsonAsync<JsonElement>(
            new Uri($"/api/v1/search?limit=200&query={Uri.EscapeDataString($"to:{address}")}", UriKind.Relative));
        return
        [
            .. json.GetProperty("messages").EnumerateArray().Select(m => new Mail(
                m.GetProperty("ID").GetString()!,
                m.GetProperty("To")[0].GetProperty("Address").GetString()!,
                m.GetProperty("Subject").GetString()!,
                m.GetProperty("Attachments").GetInt32())),
        ];
    }

    /// <summary>Alert e-mails only: registration also mails a confirmation link to the same address.</summary>
    public async Task<IReadOnlyList<Mail>> AlertsToAsync(string address) =>
        [.. (await ToAsync(address)).Where(m => m.Subject.Contains(Mail.AlertMarker, StringComparison.Ordinal))];

    public void Dispose() => _http.Dispose();
}
