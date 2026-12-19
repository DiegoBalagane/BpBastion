using BpBastion.Application.Abstractions;
using BpBastion.Domain.Common;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace BpBastion.Infrastructure.Persistence;

internal sealed class EfUnitOfWork(BpDbContext db, IDomainEventDispatcher dispatcher) : IUnitOfWork
{
    // SQL Server: 2601 = unique index violation, 2627 = unique/primary key constraint violation.
    private const int UniqueIndexViolation = 2601;
    private const int UniqueConstraintViolation = 2627;

    public async Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        var aggregates = db.ChangeTracker.Entries<IAggregateRoot>()
            .Select(e => e.Entity)
            .Where(a => a.DomainEvents.Count > 0)
            .ToList();
        var domainEvents = aggregates.SelectMany(a => a.DomainEvents).ToList();

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            throw new ConcurrencyConflictException("The aggregate was changed by another request.", ex);
        }
        catch (DbUpdateException ex) when (ex.InnerException is SqlException
        {
            Number: UniqueIndexViolation or UniqueConstraintViolation,
        })
        {
            // Two concurrent first writes of the same (user, day) or (day, slot) lose the race on the unique index.
            throw new ConcurrencyConflictException("A concurrent request created the same record.", ex);
        }

        // Cleared only after the commit: a failed save keeps the events with the (discarded) aggregate.
        foreach (var aggregate in aggregates)
        {
            aggregate.ClearDomainEvents();
        }

        if (domainEvents.Count > 0)
        {
            await dispatcher.DispatchAsync(domainEvents, cancellationToken);
        }
    }
}
