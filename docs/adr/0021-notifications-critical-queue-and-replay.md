# 0021 - Alert notifications, critical queue and dead-letter replay

Status: accepted (S06b)

## Context

Spec 5.4.A steps 4-5 turn `AlertRaised` into an e-mail, with critical alerts sent at higher priority. Spec 5.5 asks for a way to replay poison messages from `_error`. S06a delivered the outbox, inbox and retry pipeline with a placeholder consumer.

## Decisions

1. **Critical alerts are a separate message type, `CriticalAlertRaised`.** The mapper publishes it instead of `AlertRaised` when the severity is Critical. Each type gets its own exchange, so the critical queue receives only critical alerts, with its own prefetch (4) and concurrency (4). Alternatives rejected: a RabbitMQ priority queue (needs `x-max-priority`, no isolation from a slow consumer, ordering effects), header or routing-key filters (custom headers were avoided in S06a, and a topic/direct exchange breaks MassTransit's per-type conventions), one queue with a consumer-side branch (a backlog still delays critical mail). The contract is additive (ADR 0019); no existing type changed.
2. **One use case, two thin consumers.** `SendAlertNotificationHandler` loads the alert with its owner's e-mail in one query (`AlertNotificationReader`, parameterized, filtered by alert id and user id), skips when the alert or account is gone or the alert is no longer Open, renders `AlertEmailTemplate` and calls `INotificationSender`. Idempotency is the consumer inbox (message id = alert id). The e-mail address lives on `auth.User` (S10a), not in the settings table.
3. **MailKit 5.1.1 (MIT)** behind `INotificationSender`. Credentials from environment only, required together, refused without TLS. Delivery failures are rethrown without recipient or server text because exception text reaches logs and `_error` headers. `Notifications:SimulateDeliveryFailure` swaps in a failing sender for failure drills and is rejected outside Development.
4. **Replay is an Admin endpoint, not a CLI.** `POST /api/admin/queues/{queue}/replay` reuses the Admin policy, JWT identity, per-user rate limiting and structured audit log, and the Api already holds the broker configuration in every environment; a CLI would need its own host, credentials and an audit trail. It uses plain AMQP (RabbitMQ.Client, already a transitive dependency of MassTransit.RabbitMQ) instead of the Management HTTP API, so no plugin or second credential is required, and it never creates queues.
5. **Replay safety.** Queue names come from an allowlist (`QueueNames.Replayable`), never from free input. Publish with confirms and `mandatory` before ack, so a failure leaves the message in `_error`. Transient MassTransit headers are removed and the AMQP message id restored from `MT-OriginalMessageId` (scheduled redelivery re-sends under a new broker id), so the inbox deduplicates by the original id. Limit 5 calls/minute/admin, at most 500 messages per call.

## Consequences

- Alerts raised before this change and still queued as `AlertRaised` with severity Critical are handled by the routine consumer (which does not look at the severity), so nothing is lost on deploy.
- A replayed message that fails again is not scheduled for redelivery (the count is inside the envelope) and goes back to `_error` after its immediate retries.
- The replayer does not filter messages of erased users; the consumer skips them because the alert is gone (privacy.md).
- Each future consumer queue must be added to `QueueNames.Replayable`.
- RabbitMQ.Client is used directly from Infrastructure while its version is chosen by MassTransit.RabbitMQ; revisit when MassTransit is upgraded.
