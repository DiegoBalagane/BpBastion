using BpBastion.Application.Reports;
using BpBastion.Domain.Common;
using BpBastion.Infrastructure.Reports.Storage;

namespace BpBastion.IntegrationTests.Persistence;

/// <summary>The local-volume report store on a real folder (ADR 0023); needs no database.</summary>
public sealed class ReportStorageTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("bpbastion-storage-").FullName;
    private readonly LocalReportStorage _storage;
    private readonly UserId _owner = new(Guid.NewGuid());
    private readonly Guid _report = Guid.NewGuid();

    public ReportStorageTests() => _storage = new LocalReportStorage(new ReportStorageOptions { RootPath = _root, MaxFileBytes = 1024 });

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public async Task Save_ThenOpen_ReturnsTheBytes_OnlyToTheOwner_AndLeavesNoTemporaryFile()
    {
        var key = await _storage.SaveAsync(_owner, _report, ReportArtifact.Pdf, new byte[] { 1, 2, 3 }, default);

        (await ReadAsync(_owner, key, ReportArtifact.Pdf)).ShouldBe([1, 2, 3]);
        (await ReadAsync(new UserId(Guid.NewGuid()), key, ReportArtifact.Pdf)).ShouldBeNull();
        (await ReadAsync(_owner, key, ReportArtifact.Data)).ShouldBeNull();
        Directory.GetFiles(_root, "*", SearchOption.AllDirectories).ShouldHaveSingleItem();
    }

    [Theory]
    [InlineData("../secret")]
    [InlineData("..\\secret")]
    [InlineData("00000000000000000000000000000000")]
    [InlineData("")]
    public async Task Open_KeyThatIsNotAReportId_FindsNothing(string key)
    {
        // A file exactly where a naive path join of "../secret" would land.
        Directory.CreateDirectory(Path.Combine(_root, _owner.Value.ToString("N")));
        await File.WriteAllTextAsync(Path.Combine(_root, "secret.pdf"), "outside the user's folder");

        (await ReadAsync(_owner, key, ReportArtifact.Pdf)).ShouldBeNull();
    }

    [Fact]
    public async Task FindKey_KnowsStoredFilesOfThatUserAndKindOnly()
    {
        var key = await _storage.SaveAsync(_owner, _report, ReportArtifact.Pdf, new byte[] { 1 }, default);

        (await _storage.FindKeyAsync(_owner, _report, ReportArtifact.Pdf, default)).ShouldBe(key);
        (await _storage.FindKeyAsync(_owner, _report, ReportArtifact.Data, default)).ShouldBeNull();
        (await _storage.FindKeyAsync(new UserId(Guid.NewGuid()), _report, ReportArtifact.Pdf, default)).ShouldBeNull();
    }

    [Fact]
    public async Task Save_OverTheSizeLimit_ThrowsAndWritesNothing()
    {
        await Should.ThrowAsync<InvalidOperationException>(
            () => _storage.SaveAsync(_owner, _report, ReportArtifact.Pdf, new byte[1025], default));

        Directory.GetFileSystemEntries(_root).ShouldBeEmpty();
    }

    private async Task<byte[]?> ReadAsync(UserId user, string key, ReportArtifact kind)
    {
        await using var stream = await _storage.OpenReadAsync(user, key, kind, default);
        if (stream is null)
        {
            return null;
        }

        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer);
        return buffer.ToArray();
    }
}
