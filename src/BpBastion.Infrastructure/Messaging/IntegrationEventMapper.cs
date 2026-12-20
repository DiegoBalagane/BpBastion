using BpBastion.Contracts.Alerts;
using BpBastion.Domain.Analysis;
using BpBastion.Domain.Common;
using MassTransit;
using DomainAlertRaised = BpBastion.Domain.Analysis.AlertRaised;
using IntegrationAlertRaised = BpBastion.Contracts.Alerts.AlertRaised;

namespace BpBastion.Infrastructure.Messaging;

/// <summary>
/// The one place where domain events become integration events (ADR 0018). Domain events without a mapping stay
/// in-process. The message id is derived from the aggregate id, so a duplicate publish is dropped by the inbox.
/// </summary>
internal static class IntegrationEventMapper
{
    public static bool IsMapped(IDomainEvent domainEvent) => domainEvent is DomainAlertRaised;

    public static Task PublishAsync(IPublishEndpoint publisher, IDomainEvent domainEvent, CancellationToken cancellationToken)
    {
        switch (domainEvent)
        {
            case DomainAlertRaised e:
                // Critical alerts get their own message type (own exchange, own queue, ADR 0021).
                if (e.Severity == AnomalySeverity.Critical)
                {
                    var critical = new CriticalAlertRaised(
                        e.AlertId.Value,
                        e.UserId.Value,
                        e.DetectorId.Value,
                        e.Severity.ToString(),
                        e.WindowFrom,
                        e.WindowTo,
                        e.OccurredAtUtc);
                    return publisher.Publish(critical, context => context.MessageId = e.AlertId.Value, cancellationToken);
                }

                var message = new IntegrationAlertRaised(
                    e.AlertId.Value,
                    e.UserId.Value,
                    e.DetectorId.Value,
                    e.Severity.ToString(),
                    e.WindowFrom,
                    e.WindowTo,
                    e.OccurredAtUtc);
                return publisher.Publish(message, context => context.MessageId = e.AlertId.Value, cancellationToken);
            default:
                throw new InvalidOperationException($"No integration mapping for {domainEvent.GetType().Name}.");
        }
    }
}
