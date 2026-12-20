# 0018 – Transactional outbox with MassTransit 8.x (Apache-2.0)

## Status
Accepted (S06a).

## Problem
NFR-REL: no integration event may be lost between the database and RabbitMQ, and consumers must tolerate duplicates. MassTransit v9 is a commercial product of Massient (license key required, NuGet `licenseUrl` points to massient.com/license); the owner accepts only free/open-source licenses.

## Decision
- **Version:** MassTransit, MassTransit.RabbitMQ, MassTransit.EntityFrameworkCore, MassTransit.Quartz **8.5.13**, the latest 8.x release, all `Apache-2.0` per their nuspec, with a native `net10.0` target (EF Core dependency 10.0.16, same as ours). RabbitMQ.Client 7.3.0 is `Apache-2.0 OR MPL-2.0`. Pinned in `Directory.Packages.props` with a "do not bump to 9.x" note. Checked 2026-12-20 against NuGet nuspecs and masstransit.io ("Massient is the new company behind the commercial release of MassTransit v9").
- **Outbox:** MassTransit EF Core outbox on `BpDbContext` (tables `bp.OutboxMessage`, `bp.OutboxState`, `bp.InboxState`, migration `MessagingInfrastructure`).
  - Api (`MessagingRole.Publisher`): `UseBusOutbox()`; the scoped `IPublishEndpoint` writes rows into the context, the bus outbox delivery service relays committed rows. No consumers, inbox cleanup disabled.
  - Worker (`MessagingRole.Consumer`): `UseEntityFrameworkOutbox<BpDbContext>` on every receive endpoint = inbox (dedup by `MessageId` per consumer for `DuplicateDetectionWindow`, default 1 day) + consumer outbox.
- **Bridge:** domain event `Domain.Analysis.AlertRaised` (raised by `Alert.Raise`) → `Contracts.Alerts.AlertRaised`. `OutboxBridgeInterceptor` (scoped EF `SaveChangesInterceptor`) publishes every mapped event of a tracked aggregate right before SaveChanges, so the alert row and its outbox row commit in one transaction. `IntegrationEventMapper` is the only mapping. The message id equals the alert id, so a duplicate publish is dropped by the inbox. A failed save detaches its outbox rows and forgets the events, so `AlertRepository`'s one-by-one retry after a unique-key race publishes exactly the alerts that end up stored.
- **Pitfalls handled:**
  - *Delivery-service lock timeouts:* `UseSqlServer()` lock provider (UPDLOCK/ROWLOCK on `OutboxState`), explicit `QueryDelay` (1 s) and `QueryTimeout` (30 s), short write transactions (the bridge adds rows, it never holds a transaction open), one publishing process.
  - *Duplicates:* inbox + deterministic message id; verified by re-publishing the same message (consumer not called again, `ReceiveCount` grew).
  - *Serialization:* contracts are positional records of primitives (`Guid`, `string`, `DateOnly`, `DateTimeOffset`), no strongly-typed ids or enums, MassTransit's System.Text.Json serializer.
  - *Privacy:* no custom headers; bodies carry ids, detector id, severity and the window only (no readings, no evidence numbers); consumers log ids and counters only.
- The Api does not wait for the bus at startup (`WaitUntilStarted = false`): with RabbitMQ down, requests still succeed and messages wait in the outbox.

## Alternatives
MassTransit v9 (commercial, rejected by licence policy); Wolverine (MIT, but would replace the spec's MassTransit topology and saga plan); a hand-written outbox table + relay (re-implements locking, ordering and inbox); publishing after commit without an outbox (loses events on a crash between commit and publish).

## Consequences
Pinned to the 8.x line: security fixes depend on 8.x maintenance; revisit if it stops. Pending `OutboxMessage` rows contain the user id, so GDPR erasure deletes them (`docs/privacy.md`); messages already in RabbitMQ (`_error`) or in the Quartz store are out of reach until the admin replay/purge tool (spec 5.5). The in-process analysis (ADR 0015) still runs after the reading commit; only the alert → message step is atomic.
