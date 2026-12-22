using System.Collections.Concurrent;
using BpBastion.Application.Notifications;
using BpBastion.Application.Reminders;
using BpBastion.Application.Reports;
using BpBastion.Domain.Analysis;
using BpBastion.Domain.Common;
using BpBastion.Domain.Measurements;

namespace BpBastion.MessagingTests.Support;

/// <summary>Counts attempts and keeps what was sent; <see cref="Failing"/> makes every send fail.</summary>
internal sealed class RecordingSender : INotificationSender
{
    private int _attempts;

    public volatile bool Failing;

    public ConcurrentQueue<EmailMessage> Sent { get; } = new();

    public int Attempts => Volatile.Read(ref _attempts);

    public Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _attempts);
        if (Failing)
        {
            throw new NotificationDeliveryException("Test delivery failure.");
        }

        Sent.Enqueue(message);
        return Task.CompletedTask;
    }
}

internal sealed class FakeAlertReader : IAlertNotificationReader
{
    public ConcurrentDictionary<AlertId, (UserId Owner, AlertNotificationData Data)> Alerts { get; } = new();

    public AlertId Add(UserId owner, AnomalySeverity severity)
    {
        var id = new AlertId(Guid.NewGuid());
        var day = new DateOnly(2026, 6, 10);
        Alerts[id] = (owner, new AlertNotificationData(
            id, "critical-threshold", severity, AlertStatus.Open, day, day, "Test explanation.",
            new Dictionary<string, decimal>(), $"{owner.Value:N}@example.test", "Test"));
        return id;
    }

    public Task<AlertNotificationData?> GetAsync(AlertId alertId, UserId userId, CancellationToken cancellationToken) =>
        Task.FromResult(Alerts.TryGetValue(alertId, out var alert) && alert.Owner == userId ? alert.Data : null);
}

internal sealed class FakeReminderReader : IReminderRecipientReader
{
    public Task<ReminderRecipient?> GetAsync(UserId userId, DateOnly localDate, Slot slot, CancellationToken cancellationToken) =>
        Task.FromResult<ReminderRecipient?>(new ReminderRecipient($"{userId.Value:N}@example.test", "Test", OptedOut: false, SlotHasSession: false));
}

/// <summary>Every report exists and belongs to whoever asks.</summary>
internal sealed class FakeReports : IReportRequests
{
    public Task<ReportSubmission> SubmitAsync(ReportRequest request, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task<ReportStatusView?> FindAsync(UserId userId, Guid reportId, CancellationToken cancellationToken) =>
        Task.FromResult<ReportStatusView?>(new ReportStatusView(
            reportId, ReportStatus.Collecting, new DateOnly(2026, 5, 1), new DateOnly(2026, 5, 31),
            DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, null, null, null, null));

    public Task<IReadOnlyList<ReportStatusView>> ListAsync(UserId userId, int limit, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task<string?> FindPdfKeyAsync(UserId userId, Guid reportId, CancellationToken cancellationToken) =>
        throw new NotSupportedException();
}

internal sealed class FakeReportData : IReportDataReader, IReportRenderer, IReportRecipientReader
{
    public static readonly byte[] Pdf = "%PDF-fake"u8.ToArray();

    public Task<DoctorReportData?> ReadAsync(UserId userId, DateOnly rangeStart, DateOnly rangeEnd, CancellationToken cancellationToken) =>
        Task.FromResult<DoctorReportData?>(SampleReport.Create(rangeStart, rangeEnd));

    public byte[] Render(DoctorReportData data, DateOnly generatedOn) => Pdf;

    public Task<ReportRecipient?> GetAsync(UserId userId, CancellationToken cancellationToken) =>
        Task.FromResult<ReportRecipient?>(new ReportRecipient($"{userId.Value:N}@example.test", "Test"));
}

internal sealed class InMemoryReportStorage : IReportStorage
{
    private readonly ConcurrentDictionary<(Guid, string, ReportArtifact), byte[]> _files = new();

    public int Count => _files.Count;

    public Task<string> SaveAsync(UserId userId, Guid reportId, ReportArtifact kind, ReadOnlyMemory<byte> content, CancellationToken cancellationToken)
    {
        var key = reportId.ToString("N");
        _files[(userId.Value, key, kind)] = content.ToArray();
        return Task.FromResult(key);
    }

    public Task<Stream?> OpenReadAsync(UserId userId, string key, ReportArtifact kind, CancellationToken cancellationToken) =>
        Task.FromResult<Stream?>(_files.TryGetValue((userId.Value, key, kind), out var bytes) ? new MemoryStream(bytes) : null);

    public Task<string?> FindKeyAsync(UserId userId, Guid reportId, ReportArtifact kind, CancellationToken cancellationToken) =>
        Task.FromResult(_files.ContainsKey((userId.Value, reportId.ToString("N"), kind)) ? reportId.ToString("N") : null);

    public Task DeleteAsync(UserId userId, string key, ReportArtifact kind, CancellationToken cancellationToken)
    {
        _files.TryRemove((userId.Value, key, kind), out _);
        return Task.CompletedTask;
    }

    public Task DeleteAllForUserAsync(UserId userId, CancellationToken cancellationToken) => Task.CompletedTask;

    public Task CheckWritableAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
