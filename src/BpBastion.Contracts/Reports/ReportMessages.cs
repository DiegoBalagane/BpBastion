namespace BpBastion.Contracts.Reports;

// Doctor report saga messages (spec 5.4.B, ADR 0022). Ids, dates of the requested range and storage keys only:
// the report's numbers are health data and never travel through the broker. Every message carries the owner's
// UserId so GDPR erasure can find undelivered outbox rows (docs/privacy.md). Versioning is additive only (ADR 0019).

/// <summary>Command from the Api: start generating a report. Message id = <see cref="ReportId"/> (inbox dedup).</summary>
/// <param name="ReportId">Report id and saga correlation id (Guid v7).</param>
/// <param name="UserId">Owner of the report.</param>
/// <param name="From">First local day of the report range.</param>
/// <param name="To">Last local day of the report range.</param>
/// <param name="RequestedAtUtc">When the Api accepted the request.</param>
public sealed record RequestDoctorReport(Guid ReportId, Guid UserId, DateOnly From, DateOnly To, DateTimeOffset RequestedAtUtc);

/// <summary>Saga → collect step: run <c>bp.usp_GetDoctorReportData</c> for the range and store the snapshot.</summary>
public sealed record CollectReportData(Guid ReportId, Guid UserId, DateOnly From, DateOnly To);

/// <summary>Collect step → saga: the data snapshot is stored under <paramref name="DataKey"/> (report storage key).</summary>
public sealed record ReportDataCollected(Guid ReportId, Guid UserId, string DataKey);

/// <summary>Saga → render step: render the PDF from the snapshot under <paramref name="DataKey"/>.</summary>
public sealed record RenderReportPdf(Guid ReportId, Guid UserId, string DataKey);

/// <summary>Render step → saga: the PDF is stored under <paramref name="PdfKey"/>.</summary>
public sealed record ReportPdfRendered(Guid ReportId, Guid UserId, string PdfKey);

/// <summary>Saga → e-mail step: send the PDF under <paramref name="PdfKey"/> to the owner's address.</summary>
public sealed record SendReportEmail(Guid ReportId, Guid UserId, string PdfKey);

/// <summary>E-mail step → saga: the report e-mail was handed to the mail server.</summary>
public sealed record ReportEmailSent(Guid ReportId, Guid UserId);

/// <summary>Scheduled by the saga when it starts (spec: 10 minutes); arriving before completion fails the report.</summary>
public sealed record ReportGenerationTimedOut(Guid ReportId, Guid UserId);

/// <summary>
/// Event: the saga ended in <c>Failed</c>. Failure info is a stable code plus the step; no exception text, which
/// could carry data.
/// </summary>
/// <param name="ReportId">The failed report.</param>
/// <param name="UserId">Owner of the report.</param>
/// <param name="FailureCode">One of <see cref="ReportFailureCodes"/>.</param>
/// <param name="FailedStep">The step that failed: <c>collect</c>, <c>render</c> or <c>email</c>; for a timeout the step in progress.</param>
public sealed record ReportGenerationFailed(Guid ReportId, Guid UserId, string FailureCode, string FailedStep);

/// <summary>Stable failure codes stored on the saga and returned by <c>GET /api/reports/{id}</c>.</summary>
public static class ReportFailureCodes
{
    /// <summary>A step consumer faulted after all retries and redeliveries (a <c>Fault&lt;T&gt;</c> arrived).</summary>
    public const string StepFaulted = "step_faulted";

    /// <summary>The saga did not complete within its timeout.</summary>
    public const string TimedOut = "timed_out";
}

/// <summary>Step names used in failure info.</summary>
public static class ReportSteps
{
    public const string Collect = "collect";
    public const string Render = "render";
    public const string Email = "email";
}
