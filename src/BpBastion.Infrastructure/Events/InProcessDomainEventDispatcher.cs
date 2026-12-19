using System.Collections.Concurrent;
using BpBastion.Application.Abstractions;
using BpBastion.Domain.Common;
using Microsoft.Extensions.DependencyInjection;

namespace BpBastion.Infrastructure.Events;

/// <summary>
/// Calls every registered <see cref="IDomainEventListener{TEvent}"/> for each event, in order. A failing handler
/// propagates: the data is already committed, so handlers must be idempotent and retryable (ADR 0007).
/// </summary>
internal sealed class InProcessDomainEventDispatcher(IServiceProvider services) : IDomainEventDispatcher
{
    private static readonly ConcurrentDictionary<Type, HandlerInvoker> Invokers = new();

    public async Task DispatchAsync(IReadOnlyCollection<IDomainEvent> domainEvents, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(domainEvents);

        foreach (var domainEvent in domainEvents)
        {
            var invoker = Invokers.GetOrAdd(
                domainEvent.GetType(),
                static type => (HandlerInvoker)Activator.CreateInstance(typeof(HandlerInvoker<>).MakeGenericType(type))!);
            await invoker.InvokeAsync(services, domainEvent, cancellationToken);
        }
    }

    private abstract class HandlerInvoker
    {
        public abstract Task InvokeAsync(IServiceProvider services, IDomainEvent domainEvent, CancellationToken cancellationToken);
    }

    private sealed class HandlerInvoker<TEvent> : HandlerInvoker
        where TEvent : IDomainEvent
    {
        public override async Task InvokeAsync(IServiceProvider services, IDomainEvent domainEvent, CancellationToken cancellationToken)
        {
            foreach (var listener in services.GetServices<IDomainEventListener<TEvent>>())
            {
                await listener.OnAsync((TEvent)domainEvent, cancellationToken);
            }
        }
    }
}
