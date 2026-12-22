# Messaging (spec 5.5, NFR-REL, NFR-RES)

How alert messages travel from the Api to an e-mail, what happens when a consumer fails, and how to find and replay poison messages. Background: ADR 0018 (outbox/inbox), 0019 (contracts), 0020 (Quartz redelivery), 0021 (notifications, critical queue, replay), 0024 (slot reminders), 0025 (ML.NET analysis batch).

## Topology

```mermaid
flowchart LR
    subgraph Api
        A[Alert.Raise] --> OB[(bp.OutboxMessage)]
        OB --> DS[bus outbox delivery service]
        ADM["POST /api/admin/queues/{queue}/replay<br/>Admin only, rate limited"]
    end

    DS -->|AlertRaised: Info, Warning| X1{{exchange AlertRaised}}
    DS -->|CriticalAlertRaised: Critical| X2{{exchange CriticalAlertRaised}}
    X1 --> Q1[alert-notifications]
    X2 --> Q2[alert-notifications-critical]

    subgraph Worker
        Q1 --> C1[SendAlertNotificationConsumer<br/>prefetch 8, concurrency 2]
        Q2 --> C2[SendCriticalAlertNotificationConsumer<br/>prefetch 4, concurrency 4]
        C1 --> H[SendAlertNotificationHandler]
        C2 --> H
        H -->|one query: alert + owner e-mail| DB[(SQL Server)]
        H --> SMTP[[SMTP server / Mailpit]]
        C1 -. consumer inbox .- DB
        C2 -. consumer inbox .- DB
    end

    C1 -. "fault, redelivery 1/5/15 min" .-> QZ[quartz scheduler queue]
    C2 -. "fault, redelivery 1/5/15 min" .-> QZ
    QZ -.-> Q1
    QZ -.-> Q2
    Q1 -. exhausted .-> E1[alert-notifications_error]
    Q2 -. exhausted .-> E2[alert-notifications-critical_error]
    E1 --> ADM
    E2 --> ADM
    ADM ==>|republish, then ack| Q1
    ADM ==>|republish, then ack| Q2
```

Every consumer queue also has a `_skipped` queue (messages MassTransit cannot deserialize or route to a consumer). The `quartz` queue belongs to the scheduler (ADR 0020); never replay it.

Queues that exist today: `alert-notifications`, `alert-notifications-critical`, `report-saga`, `report-collect`, `report-render`, `report-email`, `reminders`, `analysis-batch`. Each new consumer queue must also be added to `QueueNames.Replayable`.

### Why two message types for alerts

RabbitMQ conventions give every message type its own exchange. Critical alerts (BR-7) are published as `CriticalAlertRaised` (same shape as `AlertRaised`), so they land only in `alert-notifications-critical`, which has its own consumer and concurrency. A backlog or a slow SMTP server on routine alerts cannot delay a critical e-mail. No header filtering and no priority-queue plugin are needed.

## Consumer pipeline and retries

Per receive endpoint, outermost first (`UseBpResilience`):

| Step | Behaviour | Default | Config |
|---|---|---|---|
| 1. Scheduled redelivery | after the immediate retries are exhausted, the message is re-sent through the Quartz scheduler | after 1, 5, 15 min | `Messaging:Retry:RedeliveryIntervals` |
| 2. Immediate retry | the consumer is invoked again at once | 3 retries | `Messaging:Retry:ImmediateRetries` |
| 3. Consumer inbox (EF) | each attempt is a fresh transaction; a message id already consumed is acknowledged without running the consumer | window 1 day | `Messaging:Outbox:DuplicateDetectionWindow` |
| 4. Error queue | after the last redelivery fails, the message moves to `<queue>_error` with `MT-Fault-*` headers | - | - |

Worst case: 4 deliveries x (1 + 3) = 16 attempts over about 21 minutes, then `_error`. A mail server that is down for a few minutes therefore costs no message.

What the consumers skip instead of failing (acknowledged, logged by id, never retried): the alert or its owner no longer exists (erased account, purged seed) and the alert is no longer `Open` (acknowledged or superseded before the mail was sent).

## E-mail delivery

- Port `INotificationSender` (Application); SMTP adapter `SmtpNotificationSender` (MailKit) in Infrastructure; one short connection per message.
- Configuration (section `Notifications:Smtp`, defaults match Mailpit from `deploy/docker-compose.yml`): `Host`, `Port`, `Security` (`None`, `StartTls`, `SslOnConnect`), `FromAddress`, `FromName`, `TimeoutSeconds`. Credentials `Notifications__Smtp__Username` / `Notifications__Smtp__Password` come from environment or user-secrets only; both must be set together and require TLS (startup fails otherwise). They are never logged.
- The e-mail body holds the explanation sentence, the period and the key values of the alert (it is the product). The subject, the logs and the error-queue headers hold no values: ids only, and failures are rethrown as `NotificationDeliveryException` without recipient or server text.
- Recipient: `auth.User.Email` and display name, loaded together with the alert in one parameterized query (`AlertNotificationReader`), filtered by alert id and user id.
- Critical alerts always carry the BR-7 text with 112; every mail carries the disclaimer.
- Development: Mailpit UI http://127.0.0.1:8025, API `GET http://127.0.0.1:8025/api/v1/messages`.
- Failure drill (Development only): `Notifications__SimulateDeliveryFailure=true` makes every send fail. The setting is rejected at startup in any other environment.

## Inspecting poison messages

1. RabbitMQ Management (http://127.0.0.1:15672, credentials of `RABBITMQ_DEFAULT_USER`): Queues, open `alert-notifications_error` or `alert-notifications-critical_error`. The ready count is the number of poison messages.
2. Open the queue's "Get messages" panel with `Ack mode: Nack message requeue true` to peek without removing. Useful headers: `MT-Fault-Message` (cause, deliberately free of values), `MT-Fault-ExceptionType`, `MT-Fault-Timestamp`, `MT-Fault-ConsumerType`, `MT-OriginalMessageId`.
3. The body is the MassTransit envelope with ids only (alert id, user id, detector, severity, window). Health values are in the database, not in the message.
4. Worker logs show `Alert notification ... alert <id>, message <id>, retry n, redelivery n` per attempt and the MassTransit `R-FAULT` line when the message is moved to `_error`.

Fix the cause first (mail server reachable, credentials, configuration), then replay.

## Replaying

```
POST /api/admin/queues/{queue}/replay?max=50
Authorization: Bearer <access token of a user in role Admin>
```

`{queue}` is the consumer queue (`alert-notifications` or `alert-notifications-critical`), not the `_error` name. `max` is 1-500 (default 50). Response:

```json
{ "queue": "alert-notifications", "errorQueue": "alert-notifications_error", "moved": 2, "remaining": 0, "messageIds": ["..."] }
```

| Status | Meaning |
|---|---|
| 200 | `moved` messages were re-published to the original queue; `remaining` are still in `_error` |
| 400 `messaging.unknown_queue` / `messaging.invalid_count` | queue not on the allowlist, or `max` out of range |
| 401 / 403 | not authenticated / not in role `Admin` |
| 404 `messaging.queue_not_found` | the queue or its `_error` queue does not exist on the broker (nothing is created) |
| 429 | rate limit: 5 calls per minute per admin (`RateLimiting:AdminReplay`) |
| 503 `messaging.broker_unavailable` | RabbitMQ unreachable |

How it works (`RabbitMqDeadLetterReplayer`, plain AMQP): `basic.get` from `<queue>_error` without auto-ack, publish to the default exchange with the original queue as routing key (publisher confirms, `mandatory`), then ack. If the publish fails the message stays in `_error`. MassTransit's transient headers (`MT-Fault-*`, `MT-Reason`, `MT-Redelivery-Count`, `MT-Quartz-*`, `MT-Scheduling-TokenId`) are removed and the AMQP message id is set back to `MT-OriginalMessageId`, so the consumer inbox sees the original id.

Good to know:
- Safe to repeat: a crash between publish and ack duplicates a message; the inbox drops the duplicate. A message that was consumed fine in the meantime is skipped the same way.
- A replayed message that faults again gets its immediate retries but no new scheduled redelivery (the redelivery count travels inside the envelope) and returns to `_error`.
- Messages of erased users are not filtered by the replayer; the consumer finds no alert and skips them (`SkippedMissing`). Purging a queue is done in RabbitMQ Management.
- Audit: each call logs one warning from category `BpBastion.Audit.DeadLetterReplay` with the admin's user id, the queue, counts and the moved message ids (event ids 5001 replayed, 5002 rejected). No content.
- Granting the role (ADR 0039): `docker compose -f deploy/docker-compose.yml exec api dotnet BpBastion.Api.dll admin grant --email <address>`, then sign in, turn on two-step verification in the settings and use a session that passed it.
- Queue `account-email` (`AccountEmailRequested`, ADR 0039) sends confirmation and password-reset mails; it is replayable like the others.

## Slot reminders (ADR 0024)

```mermaid
flowchart LR
    subgraph Worker
        J["MissingSlotReminderJob<br/>Quartz, every minute, DisallowConcurrentExecution"] --> H[DispatchSlotRemindersHandler]
        H -->|1. map new zones| TZ[(bp.TimeZoneMap)]
        H -->|2. one call, all users| P["bp.usp_GetMissingSlots(@AsOfUtc)"]
        H -->|3. ONE SaveChanges| T[(bp.ReminderSent + bp.OutboxMessage)]
        T --> DS[bus outbox delivery service]
        DS --> Q[reminders]
        Q --> C["SendReminderConsumer<br/>prefetch 8, concurrency 2"]
        C --> RH[SendReminderHandler]
        RH --> SMTP[[SMTP server / Mailpit]]
    end
```

- Message: `SlotReminderDue(ReminderId, UserId, LocalDate, Slot, DueAtUtc)`; message id = `ReminderId` (the `bp.ReminderSent` row), so the consumer inbox drops a duplicate. The unique key `(UserId, LocalDate, Slot)` makes a second reminder for the slot impossible.
- Configuration (Worker, section `Reminders`): `MaxOverdue` (default 12 h: later slots are not reminded), `BatchSize` (default 1000 per scan).
- The consumer re-checks at delivery: account erased, opt-out set meanwhile or session recorded meanwhile skip the e-mail and are logged as `SkippedMissing` / `SkippedOptedOut` / `SkippedMeasured`.
- A zone with no Windows equivalent is logged once per Worker process; its users get no reminders.
- Check by hand: `select * from bp.ReminderSent`, mails in Mailpit (http://127.0.0.1:8025), `quartz.QRTZ_TRIGGERS` group `reminders`.

## Doctor report saga (ADR 0022)

```mermaid
stateDiagram-v2
    [*] --> Initial: POST /api/reports (row + RequestDoctorReport in one transaction)
    Initial --> Collecting: RequestDoctorReport / publish CollectReportData, schedule timeout
    Collecting --> Rendering: ReportDataCollected / publish RenderReportPdf
    Rendering --> Delivering: ReportPdfRendered / publish SendReportEmail
    Delivering --> Completed: ReportEmailSent / cancel timeout
    Collecting --> Failed: Fault of CollectReportData or timeout
    Rendering --> Failed: Fault of RenderReportPdf or timeout
    Delivering --> Failed: Fault of SendReportEmail or timeout
```

| Queue | Consumer (Worker) | Prefetch / concurrency | Redelivery |
|---|---|---|---|
| `report-saga` | `ReportGenerationStateMachine` (EF repository, optimistic) | 16 / 8 | global (`Messaging:Retry`) |
| `report-collect` | `CollectReportDataConsumer` (T-SQL data collector) | 8 / 4 | `Reports:StepRedeliveryIntervals` (30 s, 2 min) |
| `report-render` | `RenderReportPdfConsumer` (QuestPDF) | 2 / 2 | same |
| `report-email` | `SendReportEmailConsumer` (PDF attachment) | 8 / 2 | same |

Configuration (Worker): `Reports:SagaTimeout` (default 10 min), `Reports:StepRedeliveryIntervals`. Api: `Reports:MaxRangeDays` (366). Storage (Api and Worker, same folder): `Reports:Storage:RootPath` (required outside Development; Development default `%LOCALAPPDATA%/BpBastion/reports`), `Reports:Storage:MaxFileBytes` (20 MiB), ADR 0023. Fault drill: make a step fail for real (e.g. point `Reports:Storage:RootPath` of the Worker at a read-only folder), timeout drill: stop the Worker and set `Reports:SagaTimeout=00:00:10`. Status: `GET /api/reports/{id}` (`requested`, `collecting`, `rendering`, `delivering`, `completed`, `failed` with `failureCode` `step_faulted`/`timed_out` and `failedStep`).

## ML.NET analysis batch (ADR 0025)

```mermaid
flowchart LR
    subgraph Api
        RUN["POST /api/analysis/run<br/>202, 3 per 10 min per user"] --> OB[(bp.OutboxMessage)]
    end
    subgraph Worker
        J["MlAnalysisBatchJob<br/>Quartz, daily at HourUtc"] -->|one query for all users| H[EnqueueMlAnalysisBatchHandler]
        H -->|chunks of 200, one SaveChanges each| OB2[(bp.OutboxMessage)]
        OB --> DS[bus outbox delivery service]
        OB2 --> DS
        DS --> Q[analysis-batch]
        Q --> C["RunMlAnalysisConsumer<br/>prefetch 4, concurrency 2"]
        C --> RA[RunAnalysisHandler<br/>mlnet-spike + mlnet-changepoint]
        RA -->|new alerts| AR[AlertRaised via consumer outbox]
    end
```

- Message: `RunMlAnalysis(RequestId, UserId, From, To, Trigger)`; message id = `RequestId` (consumer inbox dedup). Ids and dates only.
- Configuration (Worker, section `Analysis`): `Ml:TrainingWindowDays` (30), `Ml:MaxGapDays` (3), `Ml:EvaluationDays` (30), `Ml:Spike:{Confidence,PValueHistoryLength}` (99.9 / 21), `Ml:ChangePoint:{Confidence,ChangeHistoryLength}` (95 / 7); `Analysis:Ml:Batch:{HourUtc,ChunkSize}` (3 / 200). The Api reads `Analysis:Ml:EvaluationDays` and `RateLimiting:AnalysisRun:{PermitLimit,WindowSeconds}` (3 / 600).
- A run is idempotent (BR-13): a second run over the same range creates no alerts, withdraws Open ML alerts that are no longer found (Superseded) and reopens those found again.
- Check by hand: `quartz.QRTZ_TRIGGERS` group `analysis`, Worker log lines "Nightly ML analysis queued for N user(s)" and "ML analysis <id> (nightly|on-demand): ...", `GET /api/alerts`, mails in Mailpit.
