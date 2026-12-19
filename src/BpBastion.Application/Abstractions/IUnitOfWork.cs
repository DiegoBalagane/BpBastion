namespace BpBastion.Application.Abstractions;

/// <summary>
/// Commits pending changes atomically; domain events raised by the saved aggregates are dispatched in-process
/// only after the commit succeeded.
/// </summary>
public interface IUnitOfWork
{
    Task SaveChangesAsync(CancellationToken cancellationToken);
}
