using BpBastion.Domain.Common;

namespace BpBastion.Domain.Analysis;

/// <summary>A new alert was created. Becomes the <c>AlertRaised</c> integration event through the outbox (ADR 0018).</summary>
public sealed record AlertRaised(
    AlertId AlertId,
    UserId UserId,
    DetectorId DetectorId,
    AnomalySeverity Severity,
    DateOnly WindowFrom,
    DateOnly WindowTo,
    DateTimeOffset OccurredAtUtc) : IDomainEvent;
