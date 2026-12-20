# Observability

Spec 5.10 (NFR-OBS). Decisions and alternatives: [ADR 0028](adr/0028-observability.md). Privacy rules for logs: [privacy.md](privacy.md).

## What is measured

Both processes (`bpbastion-api`, `bpbastion-worker`) export traces, metrics and logs over OTLP/gRPC.

### Traces

| Source | What it gives |
|---|---|
| ASP.NET Core | one span per request (route template, status); `/health/*` is not traced |
| SqlClient | one span per SQL command (no statement text, no parameters) |
| HttpClient | outgoing HTTP calls (the queue-length poll is suppressed) |
| `MassTransit` ActivitySource | `outbox send`, `outbox process`, `... send`, `<queue> receive`, `<queue> process` |
| `BpBastion` ActivitySource | `job missing-slot-reminders`, `job ml-analysis-batch` (Quartz has no instrumentation of its own) |

Database spans without a parent (outbox and Quartz polling) are dropped, see ADR 0028. Sampling: `Telemetry:Tracing:SampleRatio` (default 1.0, parent-based).

### Metrics

| Instrument | Type | Labels (fixed sets only) | Question it answers |
|---|---|---|---|
| `bp_readings_recorded_total` | counter | `slot` (morning, evening) | Are readings arriving? |
| `bp_anomalies_detected_total` | counter | `detector` (detector id), `severity` | Which detector raises how many new alerts, how severe? |
| `bp_report_duration_seconds` | histogram | none | How long from request to e-mail sent? |
| `bp_report_failures_total` | counter | `code` (`step_faulted`, `timed_out`), `step` (`collect`, `render`, `email`) | Are report sagas failing, and where? |
| `bp_sql_query_duration_seconds` | histogram | `query` (fixed name per call site: `history_chart`, `analysis_window`, `stats_summary`, `stats_variability`, `report_data`, `ml_batch_candidates`, `missing_slots`), `outcome` (`ok`, `error`) | Is the hand-written T-SQL fast (p95/p99)? |
| `bp_queue_length` | gauge | `queue` (the application's queues and their `_error` queues, plus `quartz`) | Is a queue backing up, is a dead-letter queue growing? Emitted by the Worker from the RabbitMQ management API every `Telemetry:QueuePollInterval` (15 s). |
| `messaging.masstransit.*` | MassTransit meter | MassTransit's | consume duration, errors, retries, outbox delivery |
| `http.server.*`, `aspnetcore.*` | ASP.NET Core meters | framework's | request rate, errors, duration per route |

No label ever holds a user id, a reading value, an e-mail address or free text. Metrics are exported every 60 s (SDK default), so a counter can lag a minute behind the event.

### Logs

Serilog, structured. In Development the console shows `[time LVL] message {properties}`; elsewhere compact JSON. The same events go to the dashboard over OTLP. Every event carries `Service`, and, inside a request, job or consumer, `CorrelationId` (the trace id) and `SpanId`. To follow one request through both processes, filter the logs by one `CorrelationId` or open the trace with that id.

Redaction safeguard (`RedactingSink`, wraps every sink): masks values of properties named like health data or secrets, scrubs e-mail addresses, JWTs, bearer tokens, `name=value` secret pairs and `120/80` pairs from every string and from the message text, masks objects by type name, and logs exceptions as type, scrubbed message and stack frames. The log statements themselves still carry ids and counts only; reviewed in S11 (all 13 templates), none needed a change.

### Health

| Endpoint | Checks | Notes |
|---|---|---|
| `/health/live` | none | the process answers; 200 |
| `/health/ready` | SQL Server, RabbitMQ (AMQP connect, 3 s), report storage write, MassTransit bus | 200 Healthy, 503 Unhealthy/Degraded |

Api: `http://localhost:5103/health/ready` (launch profile) ; Worker: `http://127.0.0.1:5205/health/ready`. The body is the bare word `Healthy`/`Unhealthy` unless the environment is Development or the caller is an authenticated `Admin` (Api only), who get per-check JSON. Probes need no token.

## Opening the dashboard

```powershell
docker compose -f deploy/docker-compose.yml --env-file deploy/.env up -d aspire-dashboard
```

- UI: http://127.0.0.1:18888 (anonymous, loopback only). *Ślady / Traces*, *Metryki / Metrics*, *Dzienniki strukturalne / Structured logs*.
- OTLP/gRPC receiver: `http://127.0.0.1:4317` (container port 18889). The Development settings already point both processes there; elsewhere set `OTEL_EXPORTER_OTLP_ENDPOINT` or `Telemetry__Otlp__Endpoint`.
- Resources appear as `bpbastion-api` and `bpbastion-worker` (the dashboard appends an instance suffix).
- Metrics: pick the resource, then the meter `BpBastion` for the custom instruments.

## Example trace

`POST /api/readings` with a critical reading (one trace id, two processes):

```
POST /api/readings/                         bpbastion-api      0.93 s
 ├─ SELECT bp.UserSettings                                      12 ms
 ├─ SELECT bp.MeasurementDay ...                                1.4 ms
 ├─ INSERT bp.MeasurementDay, Session, Reading                  1.7 ms
 ├─ SELECT bp.Alert ... (analysis after commit; alerts stored in the same request)
 ├─ outbox send                             bpbastion-api      87 ms   (message written with the alert, headers kept)
 │   └─ outbox process → MSG rabbitmq send BpBastion.Contracts.Alerts:AlertRaised
 │        └─ alert-notifications receive    bpbastion-worker   0.43 s  (parent = the publish span above)
 │             ├─ SELECT/INSERT bp.InboxState                  (duplicate protection)
 │             └─ alert-notifications process                  37 ms   (consumer: load alert + owner, send e-mail)
 └─ outbox send → ... CriticalAlertRaised → alert-notifications-critical receive/process
```

The consumer span is a child of the publish span even though the message sat in the outbox table and in RabbitMQ in between: MassTransit stores the diagnostic header with the outbox row. The same id appears as `CorrelationId` in the Api and Worker log lines of that request.

## Reproduce the checks

1. Infrastructure up (`mssql rabbitmq mailpit aspire-dashboard`), Api and Worker started as in the S06b log entry.
2. Data: `POST /api/dev/seed?scenario=critical-reading`, then a `POST /api/readings`. Open *Traces*, newest `POST /api/readings/`.
3. Metrics (wait up to a minute): `bp_readings_recorded_total`, `bp_anomalies_detected_total` on `bpbastion-api`; `bp_queue_length`, `bp_report_duration_seconds` (after a `POST /api/reports`), `bp_sql_query_duration_seconds` on both.
4. Report failure: start the Worker with `Notifications__SimulateDeliveryFailure=true`, `Reports__StepRedeliveryIntervals__0=00:00:03`, `__1=00:00:05`, request a report: `bp_report_failures_total{code=step_faulted,step=email}`. Purge `report-email_error` afterwards.
5. Health: `docker stop bpbastion-rabbitmq-1`, poll `/health/ready` (503, `rabbitmq` Unhealthy within one probe), `docker start bpbastion-rabbitmq-1` (200 again within seconds).
6. Logs: run a seeded session and `grep -iE "systolic|diastolic|pulse|[0-9]{2,3}/[0-9]{2,3}"` over the console output: nothing.

## Configuration

| Key | Default | Meaning |
|---|---|---|
| `Telemetry:Otlp:Endpoint` | empty (Development: `http://127.0.0.1:4317`) | OTLP/gRPC endpoint; empty falls back to `OTEL_EXPORTER_OTLP_ENDPOINT`, then no export |
| `Telemetry:Tracing:SampleRatio` | 1.0 | head sampling ratio, 0-1 |
| `Telemetry:QueuePollInterval` | 00:00:15 | Worker poll of the management API |
| `Messaging:RabbitMq:ManagementPort` | 15672 | management API port (same host and credentials as AMQP) |
| `Serilog:MinimumLevel` | Information, framework overrides | standard Serilog configuration |

## Limits

- No alert rules or runbooks yet (the compose stack has no alerting backend).
- Queue-length data stops while the management API or the Worker is down (the gauge is cleared, not frozen).
- `bp_sql_query_duration_seconds` covers the Dapper read side and the missing-slot procedure; EF Core queries are visible as SqlClient spans only.
- The Aspire Dashboard keeps telemetry in memory; it is a development tool.
