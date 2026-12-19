# 0007. In-process domain event dispatch after commit

- Status: accepted
- Date: 2026-12-19

## Context

Aggregates collect domain events (S01). Spec 5.3 wants them published after `SaveChanges`. Cross-process delivery will use the MassTransit transactional outbox (NFR-REL) in a later session; here only in-process delivery is needed, without MediatR.

## Decision

- `IUnitOfWork.SaveChangesAsync` (EF implementation) collects events from every tracked `IAggregateRoot`, saves, clears the events, then calls `IDomainEventDispatcher`. Nothing is dispatched if the commit fails.
- `InProcessDomainEventDispatcher` resolves `IEnumerable<IDomainEventListener<TEvent>>` from the scoped provider and awaits them in registration order (type-dispatch cached per event type, no reflection per call after the first).
- `IAggregateRoot` (non-generic) was added to the Domain so the unit of work does not need reflection.
- A listener exception propagates (no catch-and-swallow). The data is already committed, so listeners must be idempotent and the caller must treat such a failure as "saved, follow-up failed".

## Alternatives considered

- MediatR / notifications: extra dependency (and licence change) for ~40 lines.
- Dispatch inside the transaction: listeners could see uncommitted state and slow the write path.
- Swallow and log listener failures: hides lost reactions.

## Consequences

In-process dispatch is not durable. Anything that must not be lost (analysis recompute after `ReadingCorrected`, alerts) goes through the outbox when the messaging session adds it; listeners then only enqueue messages.
