namespace BpBastion.Domain.Common;

/// <summary>
/// Non-generic view of an aggregate root so the unit of work can collect domain events from any tracked aggregate.
/// </summary>
public interface IAggregateRoot
{
    IReadOnlyList<IDomainEvent> DomainEvents { get; }

    void ClearDomainEvents();
}
