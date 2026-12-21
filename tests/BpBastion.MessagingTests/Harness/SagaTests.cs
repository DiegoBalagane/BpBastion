using BpBastion.Application.Notifications;
using BpBastion.Application.Reports;
using BpBastion.Contracts.Reports;
using BpBastion.Domain.Common;
using BpBastion.Infrastructure.Persistence;
using BpBastion.Infrastructure.Reports;
using BpBastion.MessagingTests.Support;
using BpBastion.Worker.Consumers.Reports;
using Dapper;
using MassTransit;
using MassTransit.QuartzIntegration;
using MassTransit.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Quartz;
using Quartz.Impl.Matchers;

namespace BpBastion.MessagingTests.Harness;

/// <summary>The production saga, its EF repository on SQL Server and Quartz; time moves only through the scheduler.</summary>
[Collection(MessagingSuite.Name)]
public sealed class SagaTests(Containers containers)
{
    private static readonly DateOnly From = new(2026, 5, 1);
    private static readonly DateOnly To = new(2026, 5, 31);

    private readonly Replies _commands = new();
    private readonly Guid _report = Guid.NewGuid();
    private readonly UserId _user = new(Guid.NewGuid());

    private sealed record Row(string CurrentState, string? FailureCode, string? FailedStep, string? FailureDetail, string? DataKey, string? PdfKey);

    private Task<HarnessHost> StartAsync(Action<IBusRegistrationConfigurator>? bus = null, Action<IServiceCollection>? services = null) =>
        HarnessHost.StartAsync(
            containers,
            x =>
            {
                x.AddReportSaga();
                x.AddConsumer<CommandRecorder>();
                bus?.Invoke(x);
            },
            s =>
            {
                s.AddSingleton(new ReportOptions { StepRedeliveryIntervals = [TimeSpan.FromSeconds(1)] });
                s.AddSingleton(TimeProvider.System);
                s.AddSingleton(_commands);
                services?.Invoke(s);
            });

    /// <summary>What the Api does: the row in state Initial, then the request.</summary>
    private async Task<Guid> RequestAsync(HarnessHost host)
    {
        await using (var scope = host.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BpDbContext>();
            db.ReportSagas.Add(new ReportSagaState
            {
                CorrelationId = _report,
                UserId = _user.Value,
                RangeFrom = From,
                RangeTo = To,
                RequestedAtUtc = DateTimeOffset.UtcNow,
                UpdatedAtUtc = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync();
        }

        return await SendAsync(host, Request);
    }

    private RequestDoctorReport Request => new(_report, _user.Value, From, To, DateTimeOffset.UnixEpoch);

    private static async Task<Guid> SendAsync<T>(HarnessHost host, T message)
        where T : class
    {
        var id = Guid.NewGuid();
        await host.Harness.Bus.Publish(message, c => c.MessageId = id);
        return id;
    }

    private async Task<Row?> RowAsync()
    {
        await using var connection = new SqlConnection(containers.ConnectionString);
        return await connection.QuerySingleOrDefaultAsync<Row>(
            "SELECT CurrentState, FailureCode, FailedStep, FailureDetail, DataKey, PdfKey FROM bp.ReportSagaState WHERE CorrelationId = @_report",
            new { _report });
    }

    private async Task<Row> WaitForStateAsync(string state)
    {
        Row? row = null;
        await Poll.UntilAsync(async () => (row = await RowAsync())?.CurrentState == state, $"saga in state {state}");
        return row!;
    }

    private static async Task<IScheduler> SchedulerAsync(HarnessHost host) =>
        await host.Services.GetRequiredService<ISchedulerFactory>().GetScheduler();

    private static async Task WaitForTriggersAsync(HarnessHost host, int count)
    {
        var scheduler = await SchedulerAsync(host);
        await Poll.UntilAsync(
            async () => (await scheduler.GetTriggerKeys(GroupMatcher<TriggerKey>.AnyGroup())).Count == count,
            $"{count} scheduled message(s)");
    }

    [Fact]
    public async Task HappyPath_PassesThroughEveryState_PublishingOneCommandPerStep()
    {
        await using var host = await StartAsync();

        await RequestAsync(host);
        await WaitForStateAsync(ReportStates.Collecting);
        await WaitForTriggersAsync(host, 1);
        (await _commands.WaitAsync<CollectReportData>()).ShouldBe(new CollectReportData(_report, _user.Value, From, To));

        await SendAsync(host, new ReportDataCollected(_report, _user.Value, "data-key"));
        (await WaitForStateAsync(ReportStates.Rendering)).DataKey.ShouldBe("data-key");
        (await _commands.WaitAsync<RenderReportPdf>()).DataKey.ShouldBe("data-key");

        await SendAsync(host, new ReportPdfRendered(_report, _user.Value, "pdf-key"));
        (await WaitForStateAsync(ReportStates.Delivering)).PdfKey.ShouldBe("pdf-key");
        (await _commands.WaitAsync<SendReportEmail>()).PdfKey.ShouldBe("pdf-key");

        await SendAsync(host, new ReportEmailSent(_report, _user.Value));
        (await WaitForStateAsync(ReportStates.Completed)).FailureCode.ShouldBeNull();
        await WaitForTriggersAsync(host, 0); // the timeout is cancelled

        _commands.Count.ShouldBe(3);
    }

    [Theory]
    [InlineData(ReportSteps.Collect)]
    [InlineData(ReportSteps.Render)]
    [InlineData(ReportSteps.Email)]
    public async Task FaultingStepConsumer_FailsTheReportWithItsStepAndExceptionType(string failingStep)
    {
        var steps = new FailingSteps(failingStep);
        await using var host = await StartAsync(
            x =>
            {
                x.AddConsumer<CollectReportDataConsumer, CollectReportDataConsumerDefinition>();
                x.AddConsumer<RenderReportPdfConsumer, RenderReportPdfConsumerDefinition>();
                x.AddConsumer<SendReportEmailConsumer, SendReportEmailConsumerDefinition>();
            },
            s =>
            {
                s.AddSingleton<INotificationSender, RecordingSender>();
                s.AddSingleton<IReportRequests, FakeReports>();
                s.AddSingleton<IReportStorage, InMemoryReportStorage>();
                s.AddSingleton<IReportDataReader>(steps);
                s.AddSingleton<IReportRenderer>(steps);
                s.AddSingleton<IReportRecipientReader>(steps);
                s.AddScoped<CollectReportDataHandler>();
                s.AddScoped<RenderReportPdfHandler>();
                s.AddScoped<SendReportEmailHandler>();
            });

        await RequestAsync(host);
        var row = await WaitForStateAsync(ReportStates.Failed);

        row.FailureCode.ShouldBe(ReportFailureCodes.StepFaulted);
        row.FailedStep.ShouldBe(failingStep);
        row.FailureDetail.ShouldBe(typeof(InvalidOperationException).FullName);
        var failed = await _commands.WaitAsync<ReportGenerationFailed>();
        failed.ShouldBe(new ReportGenerationFailed(_report, _user.Value, ReportFailureCodes.StepFaulted, failingStep));
        await WaitForTriggersAsync(host, 0);
    }

    [Theory]
    [InlineData(ReportStates.Collecting, ReportSteps.Collect)]
    [InlineData(ReportStates.Rendering, ReportSteps.Render)]
    [InlineData(ReportStates.Delivering, ReportSteps.Email)]
    public async Task Timeout_FailsTheReportInTheStepThatWasRunning(string state, string step)
    {
        await using var host = await StartAsync();
        await RequestAsync(host);
        await WaitForStateAsync(ReportStates.Collecting);
        if (state != ReportStates.Collecting)
        {
            await SendAsync(host, new ReportDataCollected(_report, _user.Value, "data-key"));
            await WaitForStateAsync(ReportStates.Rendering);
        }

        if (state == ReportStates.Delivering)
        {
            await SendAsync(host, new ReportPdfRendered(_report, _user.Value, "pdf-key"));
            await WaitForStateAsync(ReportStates.Delivering);
        }

        await WaitForTriggersAsync(host, 1);
        using var time = new QuartzTimeAdjustment(host.Services.GetRequiredService<ISchedulerFactory>());

        await time.AdvanceTime(new ReportOptions().SagaTimeout + TimeSpan.FromSeconds(1));
        var row = await WaitForStateAsync(ReportStates.Failed);

        row.FailureCode.ShouldBe(ReportFailureCodes.TimedOut);
        row.FailedStep.ShouldBe(step);
        (await _commands.WaitAsync<ReportGenerationFailed>()).FailureCode.ShouldBe(ReportFailureCodes.TimedOut);
    }

    [Fact]
    public async Task DuplicateRequest_WhileRunning_IsIgnored()
    {
        await using var host = await StartAsync();
        await RequestAsync(host);
        await WaitForStateAsync(ReportStates.Collecting);

        // A new message id, so the inbox lets it through to the state machine.
        var duplicate = await SendAsync(host, Request);
        await host.UntilReceivedAsync(duplicate);
        await host.Harness.InactivityTask;

        (await RowAsync())!.CurrentState.ShouldBe(ReportStates.Collecting);
        _commands.Of<CollectReportData>().Count.ShouldBe(1);
        (await host.Harness.Published.Any<Fault<RequestDoctorReport>>(new CancellationToken(true))).ShouldBeFalse();
    }

    [Fact]
    public async Task LateEvents_AfterFailure_ChangeNothing()
    {
        await using var host = await StartAsync();
        await RequestAsync(host);
        await WaitForStateAsync(ReportStates.Collecting);
        await WaitForTriggersAsync(host, 1);
        using var time = new QuartzTimeAdjustment(host.Services.GetRequiredService<ISchedulerFactory>());
        await time.AdvanceTime(new ReportOptions().SagaTimeout + TimeSpan.FromSeconds(1));
        await WaitForStateAsync(ReportStates.Failed);
        await _commands.WaitAsync<ReportGenerationFailed>();
        var before = _commands.Count;

        Guid[] late =
        [
            await SendAsync(host, Request),
            await SendAsync(host, new ReportDataCollected(_report, _user.Value, "late")),
            await SendAsync(host, new ReportPdfRendered(_report, _user.Value, "late")),
            await SendAsync(host, new ReportEmailSent(_report, _user.Value)),
            await SendAsync(host, new ReportGenerationTimedOut(_report, _user.Value)),
        ];
        foreach (var id in late)
        {
            await host.UntilReceivedAsync(id);
        }

        await host.Harness.InactivityTask;
        var row = (await RowAsync())!;
        row.CurrentState.ShouldBe(ReportStates.Failed);
        row.DataKey.ShouldBeNull();
        row.PdfKey.ShouldBeNull();
        _commands.Count.ShouldBe(before);
    }

    [Fact]
    public async Task LateEvents_AfterCompletion_ChangeNothing()
    {
        await using var host = await StartAsync();
        await RequestAsync(host);
        await WaitForStateAsync(ReportStates.Collecting);
        await SendAsync(host, new ReportDataCollected(_report, _user.Value, "data-key"));
        await WaitForStateAsync(ReportStates.Rendering);
        await SendAsync(host, new ReportPdfRendered(_report, _user.Value, "pdf-key"));
        await WaitForStateAsync(ReportStates.Delivering);
        await SendAsync(host, new ReportEmailSent(_report, _user.Value));
        var completed = await WaitForStateAsync(ReportStates.Completed);
        await _commands.WaitAsync<SendReportEmail>();

        Guid[] late =
        [
            await SendAsync(host, Request),
            await SendAsync(host, new ReportDataCollected(_report, _user.Value, "late")),
            await SendAsync(host, new ReportPdfRendered(_report, _user.Value, "late")),
            await SendAsync(host, new ReportEmailSent(_report, _user.Value)),
            await SendAsync(host, new ReportGenerationTimedOut(_report, _user.Value)),
        ];
        foreach (var id in late)
        {
            await host.UntilReceivedAsync(id);
        }

        await host.Harness.InactivityTask;
        (await RowAsync()).ShouldBe(completed);
        _commands.Count.ShouldBe(3);
    }

    [Fact]
    public async Task EventForAnUnknownReport_IsDiscarded_WithoutCreatingARow()
    {
        await using var host = await StartAsync();

        var id = await SendAsync(host, new ReportDataCollected(_report, _user.Value, "data-key"));
        await host.UntilReceivedAsync(id);

        (await RowAsync()).ShouldBeNull();
        _commands.Count.ShouldBe(0);
    }

    [Fact]
    public async Task ConcurrentUpdateOfTheSagaRow_IsRetriedAndTheTransitionApplied()
    {
        var conflict = new ConflictOnce(_report);
        await using var host = await StartAsync(services: s => s.ConfigureDbContext<BpDbContext>(o => o.AddInterceptors(conflict)));
        await RequestAsync(host);
        await WaitForStateAsync(ReportStates.Collecting);

        conflict.Armed = true;
        await SendAsync(host, new ReportDataCollected(_report, _user.Value, "data-key"));
        await WaitForStateAsync(ReportStates.Rendering);
        await _commands.WaitAsync<RenderReportPdf>();
        await host.Harness.InactivityTask;

        conflict.Conflicts.ShouldBe(1);
        conflict.Failures.ShouldHaveSingleItem().ShouldBeOfType<DbUpdateConcurrencyException>();
        // RepeatableRead: the consumer outbox transaction share-locks the row it read (ADR 0022, amendment).
        conflict.IsolationLevel.ShouldBe(3);
        _commands.Of<RenderReportPdf>().Count.ShouldBe(1);
    }

    /// <summary>
    /// Changes the row, and so its rowversion, between the saga's read and its write. It has to run on the saga's own
    /// transaction: another session would only block on the lock that transaction already holds.
    /// </summary>
    private sealed class ConflictOnce(Guid report) : SaveChangesInterceptor
    {
        private int _conflicts;

        public volatile bool Armed;

        public int Conflicts => _conflicts;

        public int IsolationLevel { get; private set; }

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            var db = eventData.Context!;
            if (Armed && db.ChangeTracker.Entries<ReportSagaState>().Any(e => e.State == EntityState.Modified))
            {
                Armed = false;
                IsolationLevel = await db.Database
                    .SqlQueryRaw<int>("SELECT CAST(transaction_isolation_level AS int) AS Value FROM sys.dm_exec_sessions WHERE session_id = @@SPID")
                    .SingleAsync(cancellationToken);
                await db.Database.ExecuteSqlAsync(
                    $"UPDATE bp.ReportSagaState SET UpdatedAtUtc = UpdatedAtUtc WHERE CorrelationId = {report}", cancellationToken);
                Interlocked.Increment(ref _conflicts);
            }

            return result;
        }

        public override ValueTask<InterceptionResult> ThrowingConcurrencyExceptionAsync(
            ConcurrencyExceptionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default)
        {
            Failures.Enqueue(eventData.Exception);
            return ValueTask.FromResult(result);
        }

        public System.Collections.Concurrent.ConcurrentQueue<Exception> Failures { get; } = new();
    }

    /// <summary>Data reader, renderer and recipient reader; the chosen step throws.</summary>
    private sealed class FailingSteps(string failing) : IReportDataReader, IReportRenderer, IReportRecipientReader
    {
        private readonly FakeReportData _inner = new();

        private void Check(string step)
        {
            if (step == failing)
            {
                throw new InvalidOperationException("Test step failure.");
            }
        }

        public Task<DoctorReportData?> ReadAsync(UserId userId, DateOnly rangeStart, DateOnly rangeEnd, CancellationToken cancellationToken)
        {
            Check(ReportSteps.Collect);
            return _inner.ReadAsync(userId, rangeStart, rangeEnd, cancellationToken);
        }

        public byte[] Render(DoctorReportData data, DateOnly generatedOn)
        {
            Check(ReportSteps.Render);
            return _inner.Render(data, generatedOn);
        }

        public Task<ReportRecipient?> GetAsync(UserId userId, CancellationToken cancellationToken)
        {
            Check(ReportSteps.Email);
            return _inner.GetAsync(userId, cancellationToken);
        }
    }
}

internal sealed class CommandRecorder(Replies commands)
    : IConsumer<CollectReportData>, IConsumer<RenderReportPdf>, IConsumer<SendReportEmail>, IConsumer<ReportGenerationFailed>
{
    public Task Consume(ConsumeContext<CollectReportData> context) => Record(context.Message);

    public Task Consume(ConsumeContext<RenderReportPdf> context) => Record(context.Message);

    public Task Consume(ConsumeContext<SendReportEmail> context) => Record(context.Message);

    public Task Consume(ConsumeContext<ReportGenerationFailed> context) => Record(context.Message);

    private Task Record(object message)
    {
        commands.Add(message);
        return Task.CompletedTask;
    }
}
