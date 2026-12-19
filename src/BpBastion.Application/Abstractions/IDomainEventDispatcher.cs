using BpBastion.Domain.Common;

namespace BpBastion.Application.Abstractions;

/// <summary>
/// Delivers committed domain events to in-process handlers.
/// </summary>
public interface IDomainEventDispatcher
{
    Task DispatchAsync(IReadOnlyCollection<IDomainEvent> domainEvents, CancellationToken cancellationToken);
}
