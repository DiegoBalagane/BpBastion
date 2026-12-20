# 0020 – Delayed redelivery through the Quartz message scheduler

## Status
Accepted (S06a).

## Problem
NFR-RES: 3 immediate retries, then redelivery after 1, 5 and 15 minutes, then `_error`. RabbitMQ has no native per-message delay; MassTransit's `UseDelayedRedelivery` relies on the `rabbitmq_delayed_message_exchange` plugin.

## Decision
- Worker: `x.AddPublishMessageScheduler()`, `x.AddQuartzConsumers()` (queue `quartz`, prefetch 32, concurrency 8), `cfg.UsePublishMessageScheduler()`. Each endpoint uses `UseScheduledRedelivery` (the scheduler-based redelivery; `UseDelayedRedelivery` would need the plugin) → `UseMessageRetry(Immediate 3)` → `UseEntityFrameworkOutbox`. Intervals come from `Messaging:Retry:RedeliveryIntervals` (default 1/5/15 min).
- Quartz.NET 3.22.14 (Apache-2.0; MassTransit.Quartz 8.x is built against 3.x, not 4.x) with a **persistent ADO store** on SQL Server, schema `quartz` (official Quartz script, migration `MessagingInfrastructure`), System.Text.Json serializer, clustering on. A scheduled redelivery has already been acknowledged on RabbitMQ, so an in-memory store would lose it on a Worker restart.
- Queue `alert-notifications`: prefetch 16, concurrency 4. `_error` and `_skipped` are MassTransit's defaults.

## Alternatives
Delayed-exchange plugin (not in the stock `rabbitmq:4-management` image, an extra broker plugin to maintain, messages in the plugin's Mnesia table are not replicated); TTL + dead-letter queues per delay (topology per interval); Hangfire scheduler (another storage schema and dashboard, no gain).

## Consequences
The Worker needs SQL Server for redelivery; the `quartz` schema holds message bodies of scheduled redeliveries (ids only, ADR 0019) until they fire. Quartz logs a warning for the auto-generated instance id (harmless for one Worker). Quartz is reused later for reminders (S08).
