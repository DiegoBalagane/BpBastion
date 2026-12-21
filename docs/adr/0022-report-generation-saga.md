# 0022 - Doctor report generation saga

Status: accepted (S07a); the step stubs were replaced in S07b (ADR 0023)

## Context

Spec 3.5 and 5.4.B: a PDF report for the doctor is generated asynchronously in three steps (collect data with T-SQL, render the PDF, send it by e-mail), orchestrated by a MassTransit state machine persisted in SQL Server, with a 10-minute timeout and a status visible in the Api. S07a delivers the saga, the Api and temporary step stubs; S07b replaces the stubs with the real steps.

## Decisions

1. **States and events, exactly as the spec diagram.** `Initial --RequestDoctorReport--> Collecting` (publish `CollectReportData`, schedule the timeout), `--ReportDataCollected--> Rendering` (publish `RenderReportPdf`), `--ReportPdfRendered--> Delivering` (publish `SendReportEmail`), `--ReportEmailSent--> Completed` (cancel the timeout). `Fault<T>` of the running step → `Failed` with code `step_faulted`, the step and the exception type (never the exception message, which may carry data); the timeout → `Failed` with `timed_out` and the step that was running. Entering `Failed` publishes `ReportGenerationFailed` (no consumer yet; for the UI/e-mail later). Correlation id = report id in every message.
2. **Completed and Failed are kept, not finalized.** The Api reads them. Late or duplicate messages are ignored explicitly per state (`Ignore(...)`): a repeated request outside `Initial`, a step reply or fault of an earlier step, anything after `Completed`/`Failed`, a timeout after the end. Messages for an unknown report id (erased account) are discarded (`OnMissingInstance(Discard)`). Out-of-order messages not listed (a later step's reply in an earlier state) still fault on purpose: they mean a bug.
3. **The Api inserts the saga row in state `Initial`, together with the `RequestDoctorReport` outbox row, in one SaveChanges.** The primary key makes a repeated `POST` with the same id idempotent without a race window (same user and range → 202 with the same id and nothing published; otherwise 409 `reports.id_conflict`), and `GET` sees the report at once as `requested` instead of 404 until the saga consumes the command. The saga only drives an existing row: when the request event creates a fresh instance (no Api row, i.e. erased in the meantime), the instance is finalized and never saved. Second guard: message id = report id, so the saga endpoint's inbox drops a re-delivered command.
4. **EF saga repository on `BpDbContext` with optimistic concurrency (`rowversion`).** The repository shares the context with the consumer inbox/outbox, so a state change, the messages it publishes and the scheduled timeout commit in one transaction. Optimistic, because one report sees a handful of sequential messages: conflicts are rare (a timeout racing a step reply), no row lock is held while the state machine runs, and a conflict is a `DbUpdateConcurrencyException` that the immediate retry resolves with a fresh read. Pessimistic mode (`UPDLOCK` on load) would serialise correctly too, but holds locks for the whole consume and adds lock waits for no benefit at this contention.
5. **Timeout through the message scheduler (Quartz, ADR 0020), not a clock.** `Schedule(Timeout)` stores the token on the row; `Reports:SagaTimeout` (default 10 min). The state machine takes time from `TimeProvider` only, so the S13 MassTransit test harness can drive happy path, fault and timeout without real waiting.
6. **Step queues have a shorter redelivery policy** (`Reports:StepRedeliveryIntervals`, default 30 s and 2 min, plus 3 immediate retries per delivery) than the global 1/5/15 min, so a persistently failing step faults in about 2.5 minutes, well inside the timeout, and the report fails with its real cause. Queues: `report-saga`, `report-collect`, `report-render` (concurrency 2, spec 5.5), `report-email`; all on the replay allowlist.
7. **No compensation.** Every step only produces derived artefacts (a data snapshot, a PDF, an e-mail); nothing in the user's data changes, so there is nothing to undo. A failed report is final; the user requests a new one. Left-over files of a failed report are a storage clean-up concern for S07b, not a compensating transaction. An e-mail already sent cannot be recalled, which is why it is the last step.
8. **Messages carry ids, the requested dates and storage keys only** (ADR 0019 additive rules), and every message carries the owner's `UserId`, so GDPR erasure finds undelivered outbox rows by it.

## Alternatives considered

- A separate request table owned by the Api, with the saga created only from the message — two tables for one fact, and a window in which `GET` answers 404 or a duplicate `POST` publishes twice.
- Finalizing (deleting) the saga at the end and keeping the status elsewhere — again a second table; the saga row is the status.
- `OnUnhandledEvent(Ignore)` for everything — would also hide real ordering bugs.
- Timeout by polling `UpdatedAtUtc` from a Quartz job — a second mechanism next to the scheduler MassTransit already uses.

## Consequences

- The Api knows MassTransit's initial state name (`Initial`) because it inserts the row; `ReportStates` holds the names in one place. A MassTransit upgrade must keep that name.
- S13 harness tests must seed the saga instance in `Initial` (as the Api does) before publishing `RequestDoctorReport`.
- With the defaults, a step that keeps failing for longer than about 2.5 minutes ends in `_error` and the report in `Failed`; replaying that message later only produces a late reply, which the saga ignores.
- Erasure deletes saga rows in any state; a running saga's next messages and its pending timeout are discarded. Report files (S07b) must be deleted by the eraser through `IReportStorage`.

## Amendment (S13c)

Decision 4 says that no row lock is held while the state machine runs. That is not so: the saga is loaded inside the consumer outbox transaction, which runs at `RepeatableRead`, so the row it read stays share-locked until the commit. Two messages of one report handled at the same moment therefore end in lock waits or a deadlock victim, and only sometimes in a `rowversion` conflict. Both are resolved by the immediate retry with a fresh read, so the behaviour and the choice of optimistic mode stand; only the wording about locks was wrong.
