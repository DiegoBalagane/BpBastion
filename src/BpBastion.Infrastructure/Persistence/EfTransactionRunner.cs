using BpBastion.Application.Abstractions;
using Microsoft.EntityFrameworkCore;

namespace BpBastion.Infrastructure.Persistence;

internal sealed class EfTransactionRunner(BpDbContext db) : ITransactionRunner
{
    public Task<T> ExecuteAsync<T>(Func<CancellationToken, Task<T>> work, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(work);

        // The retrying execution strategy forbids a user transaction outside its own scope, so the whole unit
        // is retried together; every attempt starts from an empty change tracker.
        var strategy = db.Database.CreateExecutionStrategy();
        return strategy.ExecuteAsync(
            async ct =>
            {
                db.ChangeTracker.Clear();
                await using var transaction = await db.Database.BeginTransactionAsync(ct);
                var result = await work(ct);
                await transaction.CommitAsync(ct);
                return result;
            },
            cancellationToken);
    }
}
