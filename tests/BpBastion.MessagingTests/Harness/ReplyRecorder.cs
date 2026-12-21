using System.Collections.Concurrent;
using BpBastion.Contracts.Alerts;
using BpBastion.Contracts.Reports;
using BpBastion.MessagingTests.Support;
using MassTransit;

namespace BpBastion.MessagingTests.Harness;

/// <summary>
/// What a consumer or the saga published. Such messages leave through the consumer outbox, straight to the transport, so the
/// harness observers do not see them: only a real subscriber proves that they were delivered.
/// </summary>
internal sealed class Replies
{
    private readonly ConcurrentQueue<object> _received = new();

    public int Count => _received.Count;

    public IReadOnlyList<T> Of<T>() => [.. _received.OfType<T>()];

    public void Add(object message) => _received.Enqueue(message);

    public async Task<T> WaitAsync<T>()
    {
        await Poll.UntilAsync(() => Of<T>().Count > 0, $"a {typeof(T).Name} message");
        return Of<T>()[0];
    }
}

internal sealed class ReplyRecorder(Replies replies)
    : IConsumer<ReportDataCollected>, IConsumer<ReportPdfRendered>, IConsumer<ReportEmailSent>, IConsumer<AlertRaised>
{
    public Task Consume(ConsumeContext<ReportDataCollected> context) => Record(context.Message);

    public Task Consume(ConsumeContext<ReportPdfRendered> context) => Record(context.Message);

    public Task Consume(ConsumeContext<ReportEmailSent> context) => Record(context.Message);

    public Task Consume(ConsumeContext<AlertRaised> context) => Record(context.Message);

    private Task Record(object message)
    {
        replies.Add(message);
        return Task.CompletedTask;
    }
}
