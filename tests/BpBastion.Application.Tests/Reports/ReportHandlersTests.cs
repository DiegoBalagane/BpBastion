using System.Text;
using BpBastion.Application.Notifications;
using BpBastion.Application.Reports;
using BpBastion.Application.Tests.Fakes;
using BpBastion.Domain.Analysis;
using BpBastion.Domain.Common;
using BpBastion.TestSupport;
using NSubstitute;

namespace BpBastion.Application.Tests.Reports;

public class ReportHandlersTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly From = new(2026, 11, 20);
    private static readonly DateOnly To = new(2026, 12, 19);

    private readonly FakeClock _clock = new(Now);
    private readonly FakeReports _reports = new();
    private readonly FakeStorage _storage = new();

    // ---- Request ----

    private RequestReportHandler Requester(int maxDays = 90) => new(_reports, new ReportLimits(maxDays), _clock);

    [Fact]
    public async Task Request_WithoutAnId_GeneratesOneAndSubmitsTheRequest()
    {
        var result = await Requester().HandleAsync(TestUsers.Owner, null, From, To, CancellationToken.None);

        result.Value.ShouldNotBe(Guid.Empty);
        var submitted = _reports.Submitted.ShouldHaveSingleItem();
        submitted.ReportId.ShouldBe(result.Value);
        (submitted.UserId, submitted.From, submitted.To, submitted.RequestedAtUtc).ShouldBe((TestUsers.Owner, From, To, Now));
    }

    [Fact]
    public async Task Request_WithAClientId_KeepsIt_AndAnAlreadyAcceptedRetryIsASuccess()
    {
        var id = Guid.NewGuid();
        _reports.NextSubmission = ReportSubmission.AlreadyAccepted;

        var result = await Requester().HandleAsync(TestUsers.Owner, id, From, To, CancellationToken.None);

        result.Value.ShouldBe(id);
    }

    [Fact]
    public async Task Request_IdUsedByADifferentRequest_IsAConflict()
    {
        _reports.NextSubmission = ReportSubmission.IdConflict;

        var result = await Requester().HandleAsync(TestUsers.Owner, Guid.NewGuid(), From, To, CancellationToken.None);

        result.Error.ShouldBe(ReportErrors.IdConflict);
        result.Error.Type.ShouldBe(ErrorType.Conflict);
    }

    [Fact]
    public async Task Request_EmptyGuid_IsInvalid_AndNothingIsSubmitted()
    {
        var result = await Requester().HandleAsync(TestUsers.Owner, Guid.Empty, From, To, CancellationToken.None);

        result.Error.ShouldBe(ReportErrors.InvalidId);
        _reports.Submitted.ShouldBeEmpty();
    }

    [Fact]
    public async Task Request_InvertedRange_IsRejected()
    {
        var result = await Requester().HandleAsync(TestUsers.Owner, null, To, From, CancellationToken.None);

        result.Error.ShouldBe(ReportErrors.RangeInverted);
        _reports.Submitted.ShouldBeEmpty();
    }

    [Fact]
    public async Task Request_RangeLimitIsInclusive()
    {
        var atLimit = await Requester(30).HandleAsync(TestUsers.Owner, null, From, From.AddDays(29), CancellationToken.None);
        var over = await Requester(30).HandleAsync(TestUsers.Owner, null, From, From.AddDays(30), CancellationToken.None);

        atLimit.IsSuccess.ShouldBeTrue();
        over.Error.Code.ShouldBe("reports.range_too_long");
    }

    [Fact]
    public async Task Request_DateBeforeTheSupportedWindow_IsRejected()
    {
        var result = await Requester().HandleAsync(TestUsers.Owner, null, new DateOnly(1999, 1, 1), To, CancellationToken.None);

        result.Error.ShouldBe(ReportErrors.DateOutOfRange);
    }

    // ---- Status / list ----

    [Fact]
    public async Task Status_OfAnotherUsersReport_IsNotFound()
    {
        var view = _reports.Seed(TestUsers.Stranger, ReportStatus.Completed);

        var result = await new GetReportStatusHandler(_reports).HandleAsync(TestUsers.Owner, view.Id, CancellationToken.None);

        result.Error.ShouldBe(ReportErrors.NotFound);
    }

    [Fact]
    public async Task Status_OfOwnReport_IsReturned()
    {
        var view = _reports.Seed(TestUsers.Owner, ReportStatus.Rendering);

        var result = await new GetReportStatusHandler(_reports).HandleAsync(TestUsers.Owner, view.Id, CancellationToken.None);

        result.Value.Status.ShouldBe(ReportStatus.Rendering);
    }

    [Fact]
    public async Task List_AsksForTheNewestTwentyOfTheCaller()
    {
        _reports.Seed(TestUsers.Owner, ReportStatus.Completed);
        _reports.Seed(TestUsers.Stranger, ReportStatus.Completed);

        var list = await new ListReportsHandler(_reports).HandleAsync(TestUsers.Owner, CancellationToken.None);

        list.ShouldHaveSingleItem();
        _reports.LastListLimit.ShouldBe(20);
    }

    // ---- Download ----

    [Fact]
    public async Task Download_ReportOfAnotherUser_IsNotFound()
    {
        var view = _reports.Seed(TestUsers.Stranger, ReportStatus.Completed, pdfKey: "k");

        var result = await new DownloadReportHandler(_reports, _storage).HandleAsync(TestUsers.Owner, view.Id, CancellationToken.None);

        result.Error.ShouldBe(ReportErrors.NotFound);
    }

    [Theory]
    [InlineData(ReportStatus.Requested)]
    [InlineData(ReportStatus.Rendering)]
    [InlineData(ReportStatus.Failed)]
    public async Task Download_BeforeCompletion_IsNotReady(ReportStatus status)
    {
        var view = _reports.Seed(TestUsers.Owner, status);

        var result = await new DownloadReportHandler(_reports, _storage).HandleAsync(TestUsers.Owner, view.Id, CancellationToken.None);

        result.Error.ShouldBe(ReportErrors.NotReady);
    }

    [Fact]
    public async Task Download_CompletedButFileGone_IsFileMissing()
    {
        var view = _reports.Seed(TestUsers.Owner, ReportStatus.Completed, pdfKey: "gone");

        var result = await new DownloadReportHandler(_reports, _storage).HandleAsync(TestUsers.Owner, view.Id, CancellationToken.None);

        result.Error.ShouldBe(ReportErrors.FileMissing);
    }

    [Fact]
    public async Task Download_Completed_StreamsThePdfUnderADatedFileName()
    {
        var view = _reports.Seed(TestUsers.Owner, ReportStatus.Completed, pdfKey: "key-1");
        _storage.Files[("key-1", ReportArtifact.Pdf)] = Encoding.ASCII.GetBytes("%PDF-fake");

        var download = (await new DownloadReportHandler(_reports, _storage).HandleAsync(TestUsers.Owner, view.Id, CancellationToken.None)).Value;

        download.FileName.ShouldBe("bp-bastion-raport-2026-11-20_2026-12-19.pdf");
        using var reader = new StreamReader(download.Content);
        (await reader.ReadToEndAsync()).ShouldBe("%PDF-fake");
    }

    // ---- Saga steps ----

    private static DoctorReportData Data() => new(
        "Ala",
        new ReportSummary(From, To, 30, 20, 40, 80, null, 80, false, 1m, 125m, 80m, 65m, 45m, ReadingClassification.Borderline, new ReportThresholds(130, 80, 135, 85)),
        [],
        new ReportClassCounts(1, 2, 3),
        [],
        new ReportVariability(20, 6, true, null, null));

    [Fact]
    public async Task Collect_StoresTheSnapshotAndReturnsItsKey()
    {
        var view = _reports.Seed(TestUsers.Owner, ReportStatus.Collecting);
        var reader = Substitute.For<IReportDataReader>();
        reader.ReadAsync(TestUsers.Owner, From, To, Arg.Any<CancellationToken>()).Returns(Data());

        var key = await new CollectReportDataHandler(_reports, reader, _storage).HandleAsync(view.Id, TestUsers.Owner, From, To, CancellationToken.None);

        key.ShouldNotBeNull();
        _storage.Files.ShouldContainKey((key, ReportArtifact.Data));
    }

    [Fact]
    public async Task Collect_ForAnErasedReport_ReadsNothingAndStoresNothing()
    {
        var reader = Substitute.For<IReportDataReader>();

        var key = await new CollectReportDataHandler(_reports, reader, _storage).HandleAsync(Guid.NewGuid(), TestUsers.Owner, From, To, CancellationToken.None);

        key.ShouldBeNull();
        await reader.DidNotReceiveWithAnyArgs().ReadAsync(default, default, default, default);
        _storage.Files.ShouldBeEmpty();
    }

    [Fact]
    public async Task Collect_WhenTheOwnerDisappearsMidStep_TheWrittenSnapshotIsDeleted()
    {
        var view = _reports.Seed(TestUsers.Owner, ReportStatus.Collecting);
        var reader = Substitute.For<IReportDataReader>();
        reader.ReadAsync(default, default, default, default).ReturnsForAnyArgs(_ =>
        {
            _reports.Remove(view.Id); // erasure lands while the data is being read
            return Data();
        });
        var key = await new CollectReportDataHandler(_reports, reader, _storage).HandleAsync(view.Id, TestUsers.Owner, From, To, CancellationToken.None);

        key.ShouldBeNull();
        _storage.Files.ShouldBeEmpty();
    }

    [Fact]
    public async Task Render_ProducesThePdfAndDeletesTheHealthDataSnapshot()
    {
        var view = _reports.Seed(TestUsers.Owner, ReportStatus.Rendering);
        var reader = Substitute.For<IReportDataReader>();
        reader.ReadAsync(default, default, default, default).ReturnsForAnyArgs(Data());
        var dataKey = (await new CollectReportDataHandler(_reports, reader, _storage)
            .HandleAsync(view.Id, TestUsers.Owner, From, To, CancellationToken.None)).ShouldNotBeNull();
        var renderer = Substitute.For<IReportRenderer>();
        renderer.Render(Arg.Any<DoctorReportData>(), Arg.Any<DateOnly>()).Returns([1, 2, 3]);

        var pdfKey = await new RenderReportPdfHandler(_reports, _storage, renderer, _clock)
            .HandleAsync(view.Id, TestUsers.Owner, dataKey, CancellationToken.None);

        pdfKey.ShouldNotBeNull();
        _storage.Files[(pdfKey, ReportArtifact.Pdf)].ShouldBe([1, 2, 3]);
        _storage.Files.Keys.ShouldNotContain((dataKey, ReportArtifact.Data));
        renderer.Received(1).Render(Arg.Is<DoctorReportData>(d => d.DisplayName == "Ala" && d.Classes.Elevated == 3), new DateOnly(2026, 12, 20));
    }

    [Fact]
    public async Task Render_RedeliveredAfterThePdfWasStored_ReturnsTheSamePdfInsteadOfFailing()
    {
        // The files are written before the consumer's transaction commits: when the commit fails, the message comes
        // back although the PDF exists and the snapshot is already deleted.
        var view = _reports.Seed(TestUsers.Owner, ReportStatus.Rendering);
        var reader = Substitute.For<IReportDataReader>();
        reader.ReadAsync(default, default, default, default).ReturnsForAnyArgs(Data());
        var dataKey = (await new CollectReportDataHandler(_reports, reader, _storage)
            .HandleAsync(view.Id, TestUsers.Owner, From, To, CancellationToken.None)).ShouldNotBeNull();
        var renderer = Substitute.For<IReportRenderer>();
        renderer.Render(Arg.Any<DoctorReportData>(), Arg.Any<DateOnly>()).Returns([1, 2, 3]);
        var handler = new RenderReportPdfHandler(_reports, _storage, renderer, _clock);
        var first = await handler.HandleAsync(view.Id, TestUsers.Owner, dataKey, CancellationToken.None);

        var second = await handler.HandleAsync(view.Id, TestUsers.Owner, dataKey, CancellationToken.None);

        second.ShouldBe(first);
        _storage.Files[(second!, ReportArtifact.Pdf)].ShouldBe([1, 2, 3]);
    }

    [Fact]
    public async Task Render_MissingSnapshot_Throws_SoTheSagaSeesAFault()
    {
        var view = _reports.Seed(TestUsers.Owner, ReportStatus.Rendering);

        await Should.ThrowAsync<InvalidOperationException>(() =>
            new RenderReportPdfHandler(_reports, _storage, Substitute.For<IReportRenderer>(), _clock)
                .HandleAsync(view.Id, TestUsers.Owner, "missing", CancellationToken.None));
    }

    [Fact]
    public async Task SendEmail_AttachesThePdfAndAddressesTheOwner()
    {
        var view = _reports.Seed(TestUsers.Owner, ReportStatus.Delivering, pdfKey: "pdf-1");
        _storage.Files[("pdf-1", ReportArtifact.Pdf)] = [9, 8, 7];
        var recipients = Substitute.For<IReportRecipientReader>();
        recipients.GetAsync(TestUsers.Owner, Arg.Any<CancellationToken>()).Returns(new ReportRecipient("ala@example.test", "Ala"));
        var sender = Substitute.For<INotificationSender>();

        var sent = await new SendReportEmailHandler(_reports, _storage, recipients, sender)
            .HandleAsync(view.Id, TestUsers.Owner, "pdf-1", CancellationToken.None);

        sent.ShouldBeTrue();
        var message = sender.ReceivedCalls().Single().GetArguments()[0].ShouldBeOfType<EmailMessage>();
        message.ToAddress.ShouldBe("ala@example.test");
        var attachment = message.Attachments.ShouldNotBeNull().ShouldHaveSingleItem();
        attachment.ContentType.ShouldBe("application/pdf");
        attachment.FileName.ShouldBe("bp-bastion-raport-2026-11-20_2026-12-19.pdf");
        attachment.Content.ToArray().ShouldBe([9, 8, 7]);
        message.TextBody.ShouldContain(AlertEmailTemplate.Disclaimer);
    }

    [Fact]
    public async Task SendEmail_ForAnErasedReport_SendsNothing()
    {
        var sender = Substitute.For<INotificationSender>();

        var sent = await new SendReportEmailHandler(_reports, _storage, Substitute.For<IReportRecipientReader>(), sender)
            .HandleAsync(Guid.NewGuid(), TestUsers.Owner, "k", CancellationToken.None);

        sent.ShouldBeFalse();
        await sender.DidNotReceiveWithAnyArgs().SendAsync(default!, default);
    }

    [Fact]
    public async Task SendEmail_ReportWithoutAnOwnerAddress_Throws()
    {
        var view = _reports.Seed(TestUsers.Owner, ReportStatus.Delivering, pdfKey: "pdf-1");
        var recipients = Substitute.For<IReportRecipientReader>();
        recipients.GetAsync(default, default).ReturnsForAnyArgs((ReportRecipient?)null);

        await Should.ThrowAsync<InvalidOperationException>(() =>
            new SendReportEmailHandler(_reports, _storage, recipients, Substitute.For<INotificationSender>())
                .HandleAsync(view.Id, TestUsers.Owner, "pdf-1", CancellationToken.None));
    }

    private sealed class FakeReports : IReportRequests
    {
        private readonly Dictionary<Guid, (UserId Owner, ReportStatusView View, string? PdfKey)> _byId = [];

        public List<ReportRequest> Submitted { get; } = [];

        public ReportSubmission NextSubmission { get; set; } = ReportSubmission.Accepted;

        public int? LastListLimit { get; private set; }

        public ReportStatusView Seed(UserId owner, ReportStatus status, string? pdfKey = null)
        {
            var id = Guid.NewGuid();
            var view = new ReportStatusView(id, status, From, To, Now, Now, null, null, null, null);
            _byId[id] = (owner, view, pdfKey);
            return view;
        }

        public void Remove(Guid id) => _byId.Remove(id);

        public Task<ReportSubmission> SubmitAsync(ReportRequest request, CancellationToken cancellationToken)
        {
            Submitted.Add(request);
            return Task.FromResult(NextSubmission);
        }

        public Task<ReportStatusView?> FindAsync(UserId userId, Guid reportId, CancellationToken cancellationToken) =>
            Task.FromResult(_byId.TryGetValue(reportId, out var e) && e.Owner == userId ? e.View : null);

        public Task<IReadOnlyList<ReportStatusView>> ListAsync(UserId userId, int limit, CancellationToken cancellationToken)
        {
            LastListLimit = limit;
            IReadOnlyList<ReportStatusView> list = [.. _byId.Values.Where(e => e.Owner == userId).Select(e => e.View).Take(limit)];
            return Task.FromResult(list);
        }

        public Task<string?> FindPdfKeyAsync(UserId userId, Guid reportId, CancellationToken cancellationToken) =>
            Task.FromResult(_byId.TryGetValue(reportId, out var e) && e.Owner == userId ? e.PdfKey : null);
    }

    private sealed class FakeStorage : IReportStorage
    {
        public Dictionary<(string Key, ReportArtifact Kind), byte[]> Files { get; } = [];

        public Task<string> SaveAsync(UserId userId, Guid reportId, ReportArtifact kind, ReadOnlyMemory<byte> content, CancellationToken cancellationToken)
        {
            var key = $"{userId}/{reportId}/{kind}";
            Files[(key, kind)] = content.ToArray();
            return Task.FromResult(key);
        }

        public Task<Stream?> OpenReadAsync(UserId userId, string key, ReportArtifact kind, CancellationToken cancellationToken) =>
            Task.FromResult<Stream?>(Files.TryGetValue((key, kind), out var bytes) ? new MemoryStream(bytes) : null);

        public Task<string?> FindKeyAsync(UserId userId, Guid reportId, ReportArtifact kind, CancellationToken cancellationToken) =>
            Task.FromResult(Files.Keys.Where(k => k == ($"{userId}/{reportId}/{kind}", kind)).Select(k => k.Key).SingleOrDefault());

        public Task DeleteAsync(UserId userId, string key, ReportArtifact kind, CancellationToken cancellationToken)
        {
            Files.Remove((key, kind));
            return Task.CompletedTask;
        }

        public Task DeleteAllForUserAsync(UserId userId, CancellationToken cancellationToken)
        {
            Files.Clear();
            return Task.CompletedTask;
        }

        public Task CheckWritableAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
