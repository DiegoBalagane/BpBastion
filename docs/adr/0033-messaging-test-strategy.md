# 0033 – Messaging test strategy

- Status: accepted (S13c)

## What

`tests/BpBastion.MessagingTests` covers consumers, the report saga, the reminder job, the report PDF and log safety.

- **Two levels.** `Harness/` runs the production consumer definitions, saga and EF outbox/inbox on the MassTransit
  in-memory test harness with a real SQL Server. `Infrastructure/` runs the real Api and Worker hosts against
  RabbitMQ, SQL Server and Mailpit containers, because outbox delivery, redelivery, `_error` queues and replay only
  exist there.
- **No sleeps.** `Poll.UntilAsync` (with a deadline) is the only way to wait. Saga timeouts are reached with
  MassTransit's `QuartzTimeAdjustment`; retry intervals are shortened through configuration.
- **A delivery is counted by a receive observer**, not by the inbox table, so a duplicate is still observed when the
  inbox is removed and the idempotency test fails on its real assertion (two e-mails).
- **Messages sent by consumers and the saga leave through the outbox**, which the harness' publish observers do not
  see; a recording consumer collects them.
- **The two hosts both declare `Program`**, so the Api reference has an `extern alias`.
- **Contract golden files** live with the architecture tests (`Golden/`). Everything in a golden file must still be
  written and readable; a new member passes, a renamed, removed or retyped one fails. `UPDATE_GOLDEN=1` writes files
  for new messages only, so an existing file is never silently rewritten (ADR 0019).
- **PDF text** is read back with PdfPig (Apache-2.0); `Testcontainers.RabbitMq` (MIT) is the other new package.

## Why

Stages 6–8 of the spec are about behaviour across processes. The harness is fast and can inject faults; only the
containers prove that a message survives a stopped consumer.

## Alternatives

Harness only (cannot show durability or replay). One shared host for all end-to-end tests (faster, but the tests need
different worker states). Exact JSON equality for contracts (would reject additive changes).
