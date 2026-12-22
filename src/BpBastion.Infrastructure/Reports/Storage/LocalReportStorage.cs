using System.Globalization;
using BpBastion.Application.Reports;
using BpBastion.Domain.Common;

namespace BpBastion.Infrastructure.Reports.Storage;

/// <summary>
/// Local-volume <see cref="IReportStorage"/> (ADR 0023). Layout: <c>{root}/{userId:N}/{reportId:N}.{pdf|data.json}</c>.
/// Every path segment is built from a parsed <see cref="Guid"/> in the "N" format plus a fixed extension, so there is
/// no way to express <c>..</c> or a separator; a key that is not a GUID resolves to nothing. Files are written to a
/// temporary name in the same folder and moved into place, so a reader sees the old or the new file, never a part.
/// </summary>
internal sealed class LocalReportStorage(ReportStorageOptions options) : IReportStorage
{
    private const string TempPrefix = ".tmp-";

    public async Task<string> SaveAsync(UserId userId, Guid reportId, ReportArtifact kind, ReadOnlyMemory<byte> content, CancellationToken cancellationToken)
    {
        if (reportId == Guid.Empty)
        {
            throw new ArgumentException("Report id must not be empty.", nameof(reportId));
        }

        if (content.Length > options.MaxFileBytes)
        {
            throw new InvalidOperationException($"A report file may not exceed {options.MaxFileBytes} bytes.");
        }

        var key = reportId.ToString("N", CultureInfo.InvariantCulture);
        var path = PathOf(userId, key, kind) ?? throw new InvalidOperationException("Invalid report storage path.");
        await WriteAtomicAsync(path, content, cancellationToken);
        return key;
    }

    public Task<Stream?> OpenReadAsync(UserId userId, string key, ReportArtifact kind, CancellationToken cancellationToken)
    {
        var path = PathOf(userId, key, kind);
        if (path is null || !File.Exists(path))
        {
            return Task.FromResult<Stream?>(null);
        }

        try
        {
            return Task.FromResult<Stream?>(new FileStream(
                path, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 81920, FileOptions.Asynchronous | FileOptions.SequentialScan));
        }
        catch (FileNotFoundException)
        {
            return Task.FromResult<Stream?>(null);
        }
        catch (DirectoryNotFoundException)
        {
            return Task.FromResult<Stream?>(null);
        }
    }

    public Task<string?> FindKeyAsync(UserId userId, Guid reportId, ReportArtifact kind, CancellationToken cancellationToken)
    {
        var key = reportId.ToString("N", CultureInfo.InvariantCulture);
        return Task.FromResult(PathOf(userId, key, kind) is { } path && File.Exists(path) ? key : null);
    }

    public Task DeleteAsync(UserId userId, string key, ReportArtifact kind, CancellationToken cancellationToken)
    {
        if (PathOf(userId, key, kind) is { } path)
        {
            File.Delete(path); // no exception when the file does not exist
        }

        return Task.CompletedTask;
    }

    public Task DeleteAllForUserAsync(UserId userId, CancellationToken cancellationToken)
    {
        if (userId.IsEmpty)
        {
            throw new ArgumentException("User id must not be empty.", nameof(userId));
        }

        var folder = UserFolder(userId);
        if (Directory.Exists(folder))
        {
            Directory.Delete(folder, recursive: true);
        }

        return Task.CompletedTask;
    }

    public async Task CheckWritableAsync(CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(options.RootPath!);
        var probe = Path.Combine(options.RootPath!, $"{TempPrefix}health-{Guid.NewGuid():N}");
        byte[] payload = [1, 2, 3];
        await File.WriteAllBytesAsync(probe, payload, cancellationToken);
        try
        {
            var read = await File.ReadAllBytesAsync(probe, cancellationToken);
            if (!read.AsSpan().SequenceEqual(payload))
            {
                throw new IOException("Report storage returned different bytes than written.");
            }
        }
        finally
        {
            File.Delete(probe);
        }
    }

    private string UserFolder(UserId userId) => Path.Combine(options.RootPath!, userId.Value.ToString("N", CultureInfo.InvariantCulture));

    private string? PathOf(UserId userId, string key, ReportArtifact kind)
    {
        if (userId.IsEmpty || !Guid.TryParseExact(key, "N", out var id) || id == Guid.Empty)
        {
            return null;
        }

        var extension = kind switch
        {
            ReportArtifact.Pdf => "pdf",
            ReportArtifact.Data => "data.json",
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
        };
        return Path.Combine(UserFolder(userId), $"{id:N}.{extension}");
    }

    private static async Task WriteAtomicAsync(string path, ReadOnlyMemory<byte> content, CancellationToken cancellationToken)
    {
        var folder = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(folder);
        var temp = Path.Combine(folder, $"{TempPrefix}{Guid.NewGuid():N}");
        try
        {
            await using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, FileOptions.Asynchronous | FileOptions.WriteThrough))
            {
                await stream.WriteAsync(content, cancellationToken);
                await stream.FlushAsync(cancellationToken);
            }

            File.Move(temp, path, overwrite: true);
        }
        catch
        {
            File.Delete(temp);
            throw;
        }
    }
}
