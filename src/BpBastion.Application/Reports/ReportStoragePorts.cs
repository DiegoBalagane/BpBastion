using BpBastion.Domain.Common;

namespace BpBastion.Application.Reports;

/// <summary>Kind of file a report produces; decides the stored file's extension.</summary>
public enum ReportArtifact
{
    /// <summary>JSON snapshot of <see cref="DoctorReportData"/>; deleted once the PDF exists.</summary>
    Data,

    /// <summary>The rendered PDF.</summary>
    Pdf,
}

/// <summary>
/// Object store for report files (spec 5.4.B). Keys are GUIDs minted by the system, never client paths; every call is
/// scoped to the owner, so a key of another user resolves to nothing. The local-volume implementation can be swapped
/// for a blob store without touching callers.
/// </summary>
public interface IReportStorage
{
    /// <summary>Writes atomically (readers never see a partial file) and returns the key. Rewriting the same report replaces the file.</summary>
    Task<string> SaveAsync(UserId userId, Guid reportId, ReportArtifact kind, ReadOnlyMemory<byte> content, CancellationToken cancellationToken);

    /// <summary>Opens the file for reading, or null when the key is malformed, unknown or not the user's.</summary>
    Task<Stream?> OpenReadAsync(UserId userId, string key, ReportArtifact kind, CancellationToken cancellationToken);

    /// <summary>Key of a file stored earlier for this report, or null when there is none.</summary>
    Task<string?> FindKeyAsync(UserId userId, Guid reportId, ReportArtifact kind, CancellationToken cancellationToken);

    /// <summary>Deletes one file; a missing file is not an error.</summary>
    Task DeleteAsync(UserId userId, string key, ReportArtifact kind, CancellationToken cancellationToken);

    /// <summary>GDPR erasure: removes every report file of the user.</summary>
    Task DeleteAllForUserAsync(UserId userId, CancellationToken cancellationToken);

    /// <summary>Health probe: writes, reads back and deletes a throw-away file. Throws when storage is not writable.</summary>
    Task CheckWritableAsync(CancellationToken cancellationToken);
}

/// <summary>Reads the report input from the database in one round trip (<c>bp.usp_GetDoctorReportData</c>).</summary>
public interface IReportDataReader
{
    /// <summary>Null when the user no longer exists.</summary>
    Task<DoctorReportData?> ReadAsync(UserId userId, DateOnly rangeStart, DateOnly rangeEnd, CancellationToken cancellationToken);
}

/// <summary>Renders the report PDF (A4, Polish). Pure CPU work, no I/O.</summary>
public interface IReportRenderer
{
    byte[] Render(DoctorReportData data, DateOnly generatedOn);
}

/// <summary>Where the report e-mail goes. Personal data: never logged.</summary>
public sealed record ReportRecipient(string Address, string Name);

public interface IReportRecipientReader
{
    /// <summary>Null when the account is gone (erased).</summary>
    Task<ReportRecipient?> GetAsync(UserId userId, CancellationToken cancellationToken);
}

/// <summary>A report PDF opened for download.</summary>
public sealed record ReportDownload(Stream Content, string FileName);
