extern alias api;

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BpBastion.Application.Reports;
using BpBastion.Infrastructure.Reports.Pdf;
using BpBastion.MessagingTests.Infrastructure;
using BpBastion.MessagingTests.Support;
using UglyToad.PdfPig;

namespace BpBastion.MessagingTests.Reports;

/// <summary>The doctor report read back as text (spec 3.5, stage 7).</summary>
internal static class PdfText
{
    public static IReadOnlyList<string> Pages(byte[] pdf)
    {
        using var document = PdfDocument.Open(pdf);
        return [.. document.GetPages().Select(p => string.Join(' ', p.GetWords().Select(w => w.Text)))];
    }
}

public sealed class ReportRendererTests
{
    private static readonly DateOnly From = new(2026, 5, 1);
    private static readonly DateOnly To = new(2026, 5, 31);

    private static IReadOnlyList<string> Render(bool preliminary = false, int days = 3) =>
        PdfText.Pages(new QuestPdfReportRenderer().Render(
            SampleReport.Create(From, To, preliminary, dayCount: days), new DateOnly(2026, 6, 1)));

    [Fact]
    public void EveryPage_CarriesTheDisclaimerVerbatim()
    {
        // Written out, not taken from the code: a change of the wording must fail here.
        const string Disclaimer = "Informacje mają charakter orientacyjny. Aplikacja nie jest wyrobem medycznym i nie służy do diagnozy. Decyzje zdrowotne konsultuj z lekarzem.";

        var pages = Render(days: 90);

        pages.Count.ShouldBeGreaterThan(1);
        foreach (var page in pages)
        {
            page.ShouldContain(Disclaimer);
        }
    }

    [Fact]
    public void PreliminaryData_IsMarked()
    {
        var text = string.Join(' ', Render(preliminary: true));

        text.ShouldContain("WSTĘPNE", Case.Sensitive);
        text.ShouldContain("Średnia ma status „wstępne”: po wyłączeniu pierwszego dnia");
    }

    [Fact]
    public void CompleteData_HasNoPreliminaryMarker() =>
        string.Join(' ', Render()).ShouldNotContain("wstępne", Case.Insensitive);

    [Fact]
    public void Report_ShowsTheRequestedRangeAndTheUsersName()
    {
        var first = Render()[0];

        first.ShouldContain("Zakres: 2026-05-01 – 2026-05-31 (31 dni");
        first.ShouldContain("Użytkownik: Jan Testowy");
        first.ShouldContain("Wygenerowano: 2026-06-01");
    }
}

/// <summary>The PDF a user downloads after the whole saga ran on real data holds that user's data only.</summary>
[Collection(MessagingSuite.Name)]
public sealed class ReportIsolationTests(Containers containers)
{
    [Fact]
    public async Task DownloadedReport_HoldsNothingOfAnotherUser()
    {
        var settings = new HostSettings(containers);
        var logs = new LogCapture();
        await using var api = new ApiHost(settings, logs);
        await using var worker = await new WorkerHost(settings, logs).StartAsync();
        var other = await api.RegisterAsync("Obcy Zbigniew");
        await other.RecordCriticalReadingAsync(systolic: 188, diastolic: 118);
        var owner = await api.RegisterAsync("Wanda Wlasciciel");
        await owner.RecordCriticalReadingAsync(systolic: 146, diastolic: 92);

        var date = DateTime.UtcNow.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        using var requested = await owner.Client.PostAsJsonAsync("/api/reports", new { from = date, to = date });
        requested.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        var id = (await requested.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        await Poll.UntilAsync(
            async () => (await owner.Client.GetFromJsonAsync<JsonElement>(new Uri($"/api/reports/{id}", UriKind.Relative)))
                .GetProperty("status").GetString() == "completed",
            "the report completed");

        var text = string.Join(' ', PdfText.Pages(await owner.Client.GetByteArrayAsync(new Uri($"/api/reports/{id}/download", UriKind.Relative))));

        text.ShouldContain("Wanda Wlasciciel");
        text.ShouldContain("146,0/92,0");
        // A one-day report: the single day is "1 dzień", never "1 dni".
        text.ShouldNotContain(" 1 dni");
        text.ShouldNotContain("Zbigniew");
        text.ShouldNotContain("188");
        text.ShouldNotContain("118");
    }
}
