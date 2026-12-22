using System.Globalization;
using System.Text.Json;
using BpBastion.Application.Notifications;
using BpBastion.Domain.Common;

namespace BpBastion.Application.Reports;

// The three steps of the report saga (spec 5.4.B, ADR 0023). Each returns null instead of a key when the report no
// longer exists (the owner erased their account meanwhile): the consumer then publishes nothing and the saga, if it
// still exists, is left to its timeout. Step failures are exceptions, which end as Fault<T> in the saga.

/// <summary>Step 1: read the report input with one stored-procedure call and park it in storage.</summary>
public sealed class CollectReportDataHandler(IReportRequests reports, IReportDataReader reader, IReportStorage storage)
{
    public async Task<string?> HandleAsync(Guid reportId, UserId userId, DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        if (await reports.FindAsync(userId, reportId, cancellationToken) is null)
        {
            return null;
        }

        var data = await reader.ReadAsync(userId, from, to, cancellationToken);
        if (data is null)
        {
            return null;
        }

        var json = JsonSerializer.SerializeToUtf8Bytes(data, ReportJson.Options);
        var key = await storage.SaveAsync(userId, reportId, ReportArtifact.Data, json, cancellationToken);

        // Erasure racing the step: the report row is gone, so the file just written must not outlive it.
        if (await reports.FindAsync(userId, reportId, cancellationToken) is null)
        {
            await storage.DeleteAsync(userId, key, ReportArtifact.Data, cancellationToken);
            return null;
        }

        return key;
    }
}

/// <summary>Step 2: render the PDF from the snapshot, store it, delete the snapshot.</summary>
public sealed class RenderReportPdfHandler(
    IReportRequests reports,
    IReportStorage storage,
    IReportRenderer renderer,
    TimeProvider clock)
{
    public async Task<string?> HandleAsync(Guid reportId, UserId userId, string dataKey, CancellationToken cancellationToken)
    {
        if (await reports.FindAsync(userId, reportId, cancellationToken) is null)
        {
            return null;
        }

        DoctorReportData data;
        await using (var stream = await storage.OpenReadAsync(userId, dataKey, ReportArtifact.Data, cancellationToken))
        {
            if (stream is null)
            {
                // The files are written before the consumer's transaction commits. When that commit fails (or the
                // process dies first) the message comes back: the snapshot is gone, but the PDF is already complete.
                return await storage.FindKeyAsync(userId, reportId, ReportArtifact.Pdf, cancellationToken)
                    ?? throw new InvalidOperationException("The report data snapshot is missing.");
            }

            data = await JsonSerializer.DeserializeAsync<DoctorReportData>(stream, ReportJson.Options, cancellationToken)
                ?? throw new InvalidOperationException("The report data snapshot is empty.");
        }

        var pdf = renderer.Render(data, DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime));
        var key = await storage.SaveAsync(userId, reportId, ReportArtifact.Pdf, pdf, cancellationToken);
        await storage.DeleteAsync(userId, dataKey, ReportArtifact.Data, cancellationToken);

        if (await reports.FindAsync(userId, reportId, cancellationToken) is null)
        {
            await storage.DeleteAsync(userId, key, ReportArtifact.Pdf, cancellationToken);
            return null;
        }

        return key;
    }
}

/// <summary>Step 3: e-mail the PDF to the owner. The body carries dates and the disclaimer, no measured values.</summary>
public sealed class SendReportEmailHandler(
    IReportRequests reports,
    IReportStorage storage,
    IReportRecipientReader recipients,
    INotificationSender sender)
{
    public const string PdfContentType = "application/pdf";

    /// <returns>True when the e-mail was handed to the mail server; false when the report is gone (erased).</returns>
    public async Task<bool> HandleAsync(Guid reportId, UserId userId, string pdfKey, CancellationToken cancellationToken)
    {
        var report = await reports.FindAsync(userId, reportId, cancellationToken);
        if (report is null)
        {
            return false;
        }

        // The report exists, so its owner's account must too (erasure removes both together): a missing address is a
        // data fault that fails the report visibly instead of leaving it waiting for its timeout.
        var recipient = await recipients.GetAsync(userId, cancellationToken)
            ?? throw new InvalidOperationException("The report owner has no e-mail address on record.");

        byte[] pdf;
        await using (var stream = await storage.OpenReadAsync(userId, pdfKey, ReportArtifact.Pdf, cancellationToken)
            ?? throw new InvalidOperationException("The report PDF is missing."))
        {
            using var buffer = new MemoryStream();
            await stream.CopyToAsync(buffer, cancellationToken);
            pdf = buffer.ToArray();
        }

        var fileName = ReportFileName.For(report.From, report.To);
        await sender.SendAsync(
            ReportEmailTemplate.Render(recipient, report.From, report.To, new EmailAttachment(fileName, PdfContentType, pdf)),
            cancellationToken);
        return true;
    }
}

/// <summary>Download of a finished report for its owner only (US-5). Foreign and unknown ids answer NotFound alike (ADR 0009).</summary>
public sealed class DownloadReportHandler(IReportRequests reports, IReportStorage storage)
{
    public async Task<Result<ReportDownload>> HandleAsync(UserId userId, Guid reportId, CancellationToken cancellationToken)
    {
        var report = await reports.FindAsync(userId, reportId, cancellationToken);
        if (report is null)
        {
            return ReportErrors.NotFound;
        }

        if (report.Status != ReportStatus.Completed)
        {
            return ReportErrors.NotReady;
        }

        var key = await reports.FindPdfKeyAsync(userId, reportId, cancellationToken);
        var stream = key is null ? null : await storage.OpenReadAsync(userId, key, ReportArtifact.Pdf, cancellationToken);
        return stream is null
            ? ReportErrors.FileMissing
            : Result.Success(new ReportDownload(stream, ReportFileName.For(report.From, report.To)));
    }
}

/// <summary>Download and attachment name: built from the date range only, never from user text.</summary>
public static class ReportFileName
{
    public static string For(DateOnly from, DateOnly to) =>
        string.Create(CultureInfo.InvariantCulture, $"bp-bastion-raport-{from:yyyy-MM-dd}_{to:yyyy-MM-dd}.pdf");
}
