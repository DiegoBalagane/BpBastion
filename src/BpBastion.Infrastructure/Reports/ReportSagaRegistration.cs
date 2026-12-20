using BpBastion.Infrastructure.Messaging;
using BpBastion.Infrastructure.Persistence;
using MassTransit;

namespace BpBastion.Infrastructure.Reports;

public static class ReportSagaRegistration
{
    /// <summary>
    /// Hosts <see cref="ReportGenerationStateMachine"/> on queue <c>report-saga</c> (ADR 0022). The EF saga repository
    /// shares <see cref="BpDbContext"/> with the consumer inbox/outbox, so a state change and the messages it
    /// publishes or schedules commit in one transaction. Needs <see cref="ReportOptions"/> and a message scheduler.
    /// </summary>
    public static IBusRegistrationConfigurator AddReportSaga(this IBusRegistrationConfigurator configurator)
    {
        ArgumentNullException.ThrowIfNull(configurator);
        configurator.AddSagaStateMachine<ReportGenerationStateMachine, ReportSagaState, ReportSagaDefinition>()
            .EntityFrameworkRepository(r =>
            {
                // Optimistic: no row lock is held while the state machine runs; a concurrent update of the same
                // report fails on RowVersion and the immediate retry re-reads the row (ADR 0022).
                r.ConcurrencyMode = ConcurrencyMode.Optimistic;
                r.ExistingDbContext<BpDbContext>();
                r.UseSqlServer();
            });
        return configurator;
    }
}

/// <summary>Queue <c>report-saga</c>: state transitions are short database writes.</summary>
public sealed class ReportSagaDefinition : SagaDefinition<ReportSagaState>
{
    private const int PrefetchCount = 16;
    private const int ConcurrentMessages = 8;

    private readonly MessagingOptions _options;

    public ReportSagaDefinition(MessagingOptions options)
    {
        _options = options;
        EndpointName = QueueNames.ReportSaga;
    }

    protected override void ConfigureSaga(
        IReceiveEndpointConfigurator endpointConfigurator,
        ISagaConfigurator<ReportSagaState> sagaConfigurator,
        IRegistrationContext context)
    {
        ArgumentNullException.ThrowIfNull(endpointConfigurator);

        // A RowVersion conflict (two messages of one report at once, e.g. a late timeout) is retried by the
        // immediate retry with a fresh read of the row.
        endpointConfigurator.UseBpResilience(context, _options, PrefetchCount, ConcurrentMessages);
    }
}
