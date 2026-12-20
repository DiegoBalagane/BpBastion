using BpBastion.Domain.Common;
using MassTransit;
using MassTransit.EntityFrameworkCoreIntegration;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace BpBastion.Infrastructure.Messaging;

/// <summary>
/// Bridges domain events to the transactional outbox (NFR-REL, ADR 0018): right before EF saves, every mapped event
/// of a tracked aggregate is published to the scoped MassTransit publish endpoint, which writes an
/// <see cref="OutboxMessage"/> row into the same <see cref="DbContext"/>. The aggregate and its outbox rows are
/// therefore committed (or rolled back) together by the same SaveChanges.
/// </summary>
/// <remarks>
/// Scoped, one per DbContext. A failed save takes its outbox rows out of the change tracker and forgets the events,
/// so a caller that retries with a subset of the aggregates (e.g. <c>AlertRepository</c> after a unique-key race)
/// publishes exactly the aggregates that end up stored.
/// </remarks>
internal sealed class OutboxBridgeInterceptor(IServiceProvider services) : SaveChangesInterceptor
{
    private readonly HashSet<IDomainEvent> _published = new(ReferenceEqualityComparer.Instance);
    private readonly List<IDomainEvent> _attemptEvents = [];
    private readonly List<EntityEntry<OutboxMessage>> _attemptRows = [];

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        ArgumentNullException.ThrowIfNull(eventData);

        // Publishing is asynchronous; no synchronous save path may carry integration events.
        if (eventData.Context is { } db && PendingEvents(db).Count > 0)
        {
            throw new InvalidOperationException("Aggregates with integration events must be saved with SaveChangesAsync.");
        }

        return result;
    }

    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(eventData);
        if (eventData.Context is not { } db)
        {
            return result;
        }

        var pending = PendingEvents(db);
        if (pending.Count == 0)
        {
            return result;
        }

        var before = db.ChangeTracker.Entries<OutboxMessage>().Where(e => e.State == EntityState.Added)
            .Select(e => e.Entity).ToHashSet(ReferenceEqualityComparer.Instance);
        var publisher = services.GetRequiredService<IPublishEndpoint>();
        foreach (var domainEvent in pending)
        {
            await IntegrationEventMapper.PublishAsync(publisher, domainEvent, cancellationToken);
            _published.Add(domainEvent);
            _attemptEvents.Add(domainEvent);
        }

        _attemptRows.AddRange(db.ChangeTracker.Entries<OutboxMessage>()
            .Where(e => e.State == EntityState.Added && !before.Contains(e.Entity)));
        return result;
    }

    public override ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
    {
        ForgetAttempt();
        return base.SavedChangesAsync(eventData, result, cancellationToken);
    }

    public override int SavedChanges(SaveChangesCompletedEventData eventData, int result)
    {
        ForgetAttempt();
        return base.SavedChanges(eventData, result);
    }

    public override Task SaveChangesFailedAsync(DbContextErrorEventData eventData, CancellationToken cancellationToken = default)
    {
        RollBackAttempt();
        return base.SaveChangesFailedAsync(eventData, cancellationToken);
    }

    public override void SaveChangesFailed(DbContextErrorEventData eventData)
    {
        RollBackAttempt();
        base.SaveChangesFailed(eventData);
    }

    private List<IDomainEvent> PendingEvents(DbContext db) =>
        [.. db.ChangeTracker.Entries<IAggregateRoot>()
            .Where(e => e.State is EntityState.Added or EntityState.Modified or EntityState.Unchanged)
            .SelectMany(e => e.Entity.DomainEvents)
            .Where(e => IntegrationEventMapper.IsMapped(e) && !_published.Contains(e))];

    private void ForgetAttempt()
    {
        _attemptEvents.Clear();
        _attemptRows.Clear();
    }

    private void RollBackAttempt()
    {
        // The rows were never committed: drop them so a later save cannot insert a message for an aggregate that
        // was not stored, and let the events be published again if their aggregate is saved again.
        foreach (var row in _attemptRows)
        {
            row.State = EntityState.Detached;
        }

        foreach (var domainEvent in _attemptEvents)
        {
            _published.Remove(domainEvent);
        }

        ForgetAttempt();
    }
}
