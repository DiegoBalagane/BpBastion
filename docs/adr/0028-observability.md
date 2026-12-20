# 0028 - Observability: OpenTelemetry, Serilog with redaction, health checks

Status: accepted (S11)

## Context

Spec 5.10 and NFR-OBS ask for traces, metrics and logs over OTLP to the Aspire Dashboard, trace propagation across RabbitMQ, custom metrics, structured logs without health data (NFR-PRIV) and health endpoints. Up to S10 the code logged ids and counts only, by discipline.

## Decisions

1. **One module for both processes.** `Infrastructure/Observability` holds the wiring (`AddBpLogging`, `AddBpTelemetry`, `AddBpHealthChecks`, `MapBpHealthEndpoints`), so the Api and the Worker cannot drift. Infrastructure now references the ASP.NET Core shared framework (Serilog.AspNetCore and the health endpoints need it); it still references no project above it.
2. **OpenTelemetry 1.22 (Apache-2.0)**: ASP.NET Core, HttpClient, SqlClient instrumentation, the `MassTransit` ActivitySource and meter, our own `BpBastion` meter and ActivitySource. OTLP/gRPC, endpoint from `Telemetry:Otlp:Endpoint` or the standard `OTEL_EXPORTER_OTLP_ENDPOINT`; empty = no export. Head sampling `Telemetry:Tracing:SampleRatio`, parent-based, so a trace is sampled whole. Exceptions are not recorded on spans and SQL text is not exported (exception text can carry values).
3. **Trace context survives the outbox.** MassTransit stores the diagnostic header with the outbox row, so `POST /api/readings` → SQL → `outbox send/process` → RabbitMQ → consumer is one trace (verified in the Aspire Dashboard and by equal `CorrelationId` in the Api and Worker logs). No custom header code was needed.
4. **Orphan database spans are dropped** by a root sampler (`OrphanDatabaseSpanSampler`). The MassTransit outbox polls SQL Server every second and Quartz polls its store; without the rule those root spans bury the real traces. SQL work inside a request, job or consumer has a parent and is kept. Quartz jobs start an `Activity` of their own (`BpTelemetry.StartJob`) so their SQL, logs and published messages share a trace.
5. **Custom metrics** (`IBpMetrics` port in Application, `BpMetrics` in Infrastructure): `bp_readings_recorded_total{slot}`, `bp_anomalies_detected_total{detector,severity}`, `bp_report_duration_seconds`, `bp_report_failures_total{code,step}`, `bp_sql_query_duration_seconds{query,outcome}`, `bp_queue_length{queue}`. Every label is a member of a fixed set; no user id, no value, no free text. `bp_anomalies_detected_total` counts alerts actually stored, not re-found duplicates. The SQL histogram is recorded where the hand-written T-SQL runs (the Dapper `IReadConnectionFactory`, the missing-slot procedure); its time covers execution up to the first result set. Queue lengths are polled from the RabbitMQ management API by the Worker only (one emitter per queue), for the application's own queues and their `_error` queues; a failed poll clears the gauge instead of leaving stale values.
6. **Serilog 4 (Apache-2.0), single logging provider.** Console (text in Development, compact JSON elsewhere) plus OTLP logs. Every event carries `Service`, `CorrelationId` (= W3C trace id) and `SpanId`. A request line (method, route, status, time) is logged without query string.
7. **Redaction safeguard (`RedactingSink`).** All sinks sit behind one wrapper that rebuilds each event: property values and the message text are scrubbed (e-mail addresses, JWTs, bearer tokens, `name=value` pairs with sensitive names, `120/80` pairs, record/anonymous-object text), properties with sensitive names (systolic, diastolic, pulse, note, evidence, e-mail, password, token and similar) are masked at any depth, non-primitive objects are masked by type name, and the exception is replaced by type, scrubbed message and stack frames. Fail closed: if scrubbing throws, the event is dropped to a fixed message. Found while verifying: Serilog turns an object that is not destructured (`{Command}`) into `ToString()` at capture time, so a record arrived as text with every member; the safeguard therefore works on text patterns, not on types alone. This is the second line; the first is still "log ids and counts only".
8. **Health endpoints.** `/health/live` runs no check. `/health/ready` runs SQL Server, RabbitMQ (an AMQP connection per probe, 3 s connect timeout), report storage write, and MassTransit's own bus check. Both are anonymous (probes carry no token) and answer 200/503. The body is the bare status word; per-check names and descriptions only in Development or for an authenticated `Admin` (the Worker has no authentication, so only in Development). Check descriptions carry exception types, never messages. Health requests are neither traced nor logged above Debug.

## Alternatives rejected

- **Prometheus + Grafana now:** spec allows it "later"; the Aspire Dashboard already covers traces, metrics and logs in one container.
- **Redaction only through destructuring policies:** misses `ToString()`, string concatenation and framework messages.
- **Serilog enrichers for `CorrelationId` headers:** the trace id is the correlation id; a second id would only have to be propagated through RabbitMQ again.
- **`AspNetCore.HealthChecks.Rabbitmq` package:** one small check class does the same without a dependency.

## Consequences

- Metrics reach the dashboard every 60 s (SDK default), so a counter appears up to a minute after the event.
- `System.Text.Json` forced Serilog.AspNetCore 10.0.0 (11.x pulled a version flagged by NU1903).
- Stack frames are logged again (ADR 0010 left them out); they hold no values and the redactor scrubs the message.
- The blood-pressure-pair pattern (two to three digits either side of a slash) can mask harmless text such as `10/12`; acceptable for a safeguard.
- Alert rules and runbooks are out of scope (no alerting backend in the compose stack).
