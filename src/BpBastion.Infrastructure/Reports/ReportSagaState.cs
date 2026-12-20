using MassTransit;

namespace BpBastion.Infrastructure.Reports;

/// <summary>
/// Persistent state of one <see cref="ReportGenerationStateMachine"/> instance, table <c>bp.ReportSagaState</c>
/// (ADR 0022). The Api inserts the row in state <c>Initial</c> together with the <c>RequestDoctorReport</c> outbox
/// row and reads it for <c>GET /api/reports/{id}</c>; afterwards only the saga writes it. Holds no health data.
/// </summary>
public sealed class ReportSagaState : SagaStateMachineInstance
{
    /// <summary>The report id.</summary>
    public Guid CorrelationId { get; set; }

    /// <summary>State name (<see cref="ReportStates"/>).</summary>
    public string CurrentState { get; set; } = ReportStates.Initial;

    public Guid UserId { get; set; }

    public DateOnly RangeFrom { get; set; }

    public DateOnly RangeTo { get; set; }

    public DateTimeOffset RequestedAtUtc { get; set; }

    public DateTimeOffset UpdatedAtUtc { get; set; }

    public DateTimeOffset? CompletedAtUtc { get; set; }

    public DateTimeOffset? FailedAtUtc { get; set; }

    /// <summary><c>ReportFailureCodes</c> value when <see cref="CurrentState"/> is <c>Failed</c>.</summary>
    public string? FailureCode { get; set; }

    /// <summary>The step that failed or was running when the timeout fired.</summary>
    public string? FailedStep { get; set; }

    /// <summary>Exception type name from the <c>Fault&lt;T&gt;</c>, never its message (which may carry data).</summary>
    public string? FailureDetail { get; set; }

    /// <summary>Report storage key of the collected data snapshot.</summary>
    public string? DataKey { get; set; }

    /// <summary>Report storage key of the rendered PDF.</summary>
    public string? PdfKey { get; set; }

    /// <summary>Quartz token of the pending timeout, cleared when it is cancelled or fired.</summary>
    public Guid? TimeoutTokenId { get; set; }

    /// <summary>Optimistic concurrency token (SQL Server <c>rowversion</c>).</summary>
    public byte[] RowVersion { get; set; } = [];
}

/// <summary>State names as stored in <see cref="ReportSagaState.CurrentState"/>.</summary>
public static class ReportStates
{
    /// <summary>MassTransit's built-in initial state: accepted by the Api, not yet picked up by the saga.</summary>
    public const string Initial = "Initial";
    public const string Collecting = "Collecting";
    public const string Rendering = "Rendering";
    public const string Delivering = "Delivering";
    public const string Completed = "Completed";
    public const string Failed = "Failed";
}
