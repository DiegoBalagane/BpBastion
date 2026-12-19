using BpBastion.Domain.Common;

namespace BpBastion.Application.Abstractions;

/// <summary>
/// In-process listener to a committed domain event. Listeners are registered in DI and must be idempotent.
/// </summary>
public interface IDomainEventListener<in TEvent>
    where TEvent : IDomainEvent
{
    Task OnAsync(TEvent domainEvent, CancellationToken cancellationToken);
}
