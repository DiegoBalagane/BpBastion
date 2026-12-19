namespace BpBastion.Domain.Common;

/// <summary>
/// Marker for in-process domain events, dispatched by Application after the unit of work commits.
/// </summary>
public interface IDomainEvent;
