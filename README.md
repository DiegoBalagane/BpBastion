# BP Bastion

A home blood-pressure tracker. You measure twice a day at fixed times; BP Bastion keeps the readings, computes the statistics a doctor asks for, flags unusual patterns, reminds you about missed measurements and produces a PDF report you can hand over. It is a modular monolith on .NET 10 with SQL Server, RabbitMQ and a React frontend, and the whole stack starts with one `docker compose` command.

> **Name:** unrelated to Azure Bastion. "Bastion" is just the idea of a fortified place for your health data.

![Today: two slots, status as glyph and text, session average](docs/img/today.png)

## What it does

- **Record** morning and evening sessions (up to three readings each, backfill of past days, edit and delete with a revision history).
- **Analyse** with T-SQL statistics (7/30-day home averages, completeness, percentiles, variability) and a classification against configurable thresholds.
- **Detect** unusual patterns with rule detectors (critical value, elevated streak, jump vs. personal baseline) and ML.NET detectors (spike, change point); a comparison matrix of all detectors is in [docs/detector-comparison.md](docs/detector-comparison.md).
- **Notify** by e-mail about alerts (critical values go through their own queue) and missed slots, with idempotent reminders.
- **Report**: a saga-driven PDF for the doctor (data snapshot, vector chart, mandatory disclaimer), downloadable and e-mailed.
- **Own your data**: JSON export and full account deletion (`/api/me`).

| History | Alerts |
|---|---|
| ![History chart with threshold bands and rolling average](docs/img/history.png) | ![Alerts with severity, explanation and evidence](docs/img/alerts.png) |

| Reports | Settings |
|---|---|
| ![Doctor reports with status and download](docs/img/reports.png) | ![Settings: time zone, measurement slots, grace period](docs/img/settings.png) |

*Screenshots show a synthetic account from the seed generator.*

## Architecture

```mermaid
flowchart LR
    Browser([Browser]) -->|http, same origin| Web["web<br/>nginx: SPA, CSP,<br/>reverse proxy /api"]
    Web -->|/api| Api["api<br/>ASP.NET Core"]
    Api <-->|EF Core, Dapper,<br/>T-SQL views and procedures| SQL[("SQL Server")]
    Api -->|transactional outbox| MQ{{"RabbitMQ"}}
    MQ --> Worker["worker<br/>MassTransit consumers,<br/>Quartz jobs, report saga,<br/>ML.NET"]
    Worker <--> SQL
    Worker -->|PDF| Files[("report volume")]
    Api -.->|download| Files
    Worker -->|SMTP| Mail["Mailpit<br/>(dev mail catcher)"]
    Api -.->|OTLP| Dash["Aspire Dashboard"]
    Worker -.->|OTLP| Dash
```

Domain ← Application ← Infrastructure / Api / Worker; `Contracts` holds the message types. Decisions are recorded as ADRs (index below); all other documents are listed in [docs/README.md](docs/README.md). Messaging details: [docs/messaging.md](docs/messaging.md); observability: [docs/observability.md](docs/observability.md).

## Tech stack

| Area | Technology |
|---|---|
| Backend | .NET 10, ASP.NET Core minimal APIs, EF Core 10, Dapper, ASP.NET Core Identity + JWT |
| Data | SQL Server 2022 (indexed views, inline TVFs, stored procedures), Quartz persistent store |
| Messaging | RabbitMQ, MassTransit 8 (outbox/inbox, saga, retries, DLQ replay) |
| Analysis | Rule detectors, ML.NET (IID spike, IID change point) |
| Reports | QuestPDF (Community License), MailKit |
| Frontend | React 19, TypeScript (strict), Vite, React Router, TanStack Query, Recharts, typed OpenAPI client |
| Observability | Serilog with redaction, OpenTelemetry, Aspire Dashboard, health checks |
| Packaging | Docker (multi-stage, non-root), Docker Compose, nginx, GitHub Actions, Dependabot |

## Quick start

Requirements: Docker with Compose v2.

```powershell
Copy-Item deploy/.env.example deploy/.env     # bash: cp deploy/.env.example deploy/.env
# edit deploy/.env: replace every placeholder (the file explains how to generate the secrets)
docker compose -f deploy/docker-compose.yml up -d --build
docker compose -f deploy/docker-compose.yml ps
```

When every service is `healthy`, open <http://localhost> (set `WEB_PORT` in `deploy/.env` if port 80 is taken), register an account (set `REGISTRATION_ENABLED=true` in `deploy/.env` first), confirm it through the e-mail in Mailpit and add a measurement. E-mails the Worker sends appear in Mailpit at <http://127.0.0.1:8025>; traces and metrics in the Aspire Dashboard at <http://127.0.0.1:18888>. For demo data, host-side development and operations, see [docs/deployment.md](docs/deployment.md).

Without Docker: .NET 10 SDK and Node 22+ are enough to build (`dotnet build -c Release`, `cd web; npm ci; npm run build`).

## Configuration

Compose reads everything from `deploy/.env` (gitignored; `deploy/.env.example` is the complete template). The services take the same values as ASP.NET Core configuration (`Section__Key` environment variables).

| Variable | Required | Purpose |
|---|---|---|
| `MSSQL_SA_PASSWORD` | yes | SQL Server `sa` password (also used in the connection string) |
| `RABBITMQ_DEFAULT_USER`, `RABBITMQ_DEFAULT_PASS` | yes | RabbitMQ credentials, shared by Api and Worker |
| `JWT_SIGNING_KEY` | yes | HMAC key for access tokens, at least 32 bytes; the example placeholder is refused outside Development |
| `WEB_PORT` | no (80) | Port of the web front door on loopback |
| `API_PORT`, `RABBITMQ_MGMT_PORT`, `MAILPIT_UI_PORT`, `ASPIRE_UI_PORT` | no | Loopback ports of the other published services |
| `BP_ENVIRONMENT` | no (`Production`) | `Development` enables the synthetic seed endpoint and OpenAPI, for demos on your own machine only |
| `ALLOWED_HOSTS` | no | Host names the Api accepts |
| `TELEMETRY_SAMPLE_RATIO` | no (1.0) | Trace sampling |
| `BP_NET_PREFIX` | no | First three octets of the front-door network, if it overlaps another Docker network |

Behaviour tuning (detectors, rate limits, reminders, report limits, SMTP) uses the `Analysis`, `RateLimiting`, `Reminders`, `Reports` and `Notifications` sections; see the ADRs and `appsettings.json`.

## Architecture decision records

| ADR | Decision |
|---|---|
| [0001](docs/adr/0001-modular-monolith.md) | Modular monolith with two processes |
| [0002](docs/adr/0002-local-infra-compose.md) | Local infrastructure via Docker Compose |
| [0003](docs/adr/0003-time-zone-and-backfill.md) | Time zone handling for future and backfill checks |
| [0004](docs/adr/0004-session-average-computed.md) | Session and day averages are computed, not stored |
| [0005](docs/adr/0005-error-taxonomy.md) | Error taxonomy and stable error codes |
| [0006](docs/adr/0006-persistence-mapping.md) | Persistence mapping and aggregate loading |
| [0007](docs/adr/0007-domain-event-dispatch.md) | In-process domain event dispatch after commit |
| [0008](docs/adr/0008-globalization-mode.md) | Disable invariant globalization mode |
| [0009](docs/adr/0009-dev-authentication.md) | Development authentication and fail-closed default |
| [0010](docs/adr/0010-api-error-handling-and-hardening.md) | API error handling, logging policy and hardening |
| [0011](docs/adr/0011-seed-generator.md) | Seed generator and Development-only seed endpoint |
| [0012](docs/adr/0012-tsql-statistics-semantics.md) | Semantics of the T-SQL statistics objects |
| [0013](docs/adr/0013-tsql-query-plans.md) | T-SQL query plans and the indexed view |
| [0014](docs/adr/0014-read-api-dapper.md) | Read API: Dapper, one batch per endpoint, range bounds |
| [0015](docs/adr/0015-rule-detectors-and-alerts.md) | Rule detectors, alert idempotency, when analysis runs |
| [0016](docs/adr/0016-identity-and-sessions.md) | Identity, JWT access tokens, rotating refresh tokens |
| [0017](docs/adr/0017-reading-history-and-erasure.md) | Reading history as a trigger-kept table (GDPR erasure) |
| [0018](docs/adr/0018-transactional-outbox-masstransit.md) | Transactional outbox with MassTransit 8.x |
| [0019](docs/adr/0019-message-contract-versioning.md) | Message contract versioning: additive only |
| [0020](docs/adr/0020-message-scheduler-quartz.md) | Delayed redelivery through the Quartz scheduler |
| [0021](docs/adr/0021-notifications-critical-queue-and-replay.md) | Alert notifications, critical queue, dead-letter replay |
| [0022](docs/adr/0022-report-generation-saga.md) | Doctor report generation saga |
| [0023](docs/adr/0023-doctor-report-pdf.md) | Doctor report: data procedure, PDF rendering, file storage |
| [0024](docs/adr/0024-slot-reminders-and-time-zones.md) | Slot reminders, time zones in T-SQL, the Worker's outbox |
| [0025](docs/adr/0025-ml-detectors-and-analysis-batch.md) | ML.NET detectors, gap policy, the analysis batch |
| [0026](docs/adr/0026-detector-comparison-endpoint.md) | Detector comparison endpoint |
| [0027](docs/adr/0027-alerts-reports-settings-ui.md) | Alerts, Reports and Settings views |
| [0028](docs/adr/0028-observability.md) | OpenTelemetry, Serilog with redaction, health checks |
| [0029](docs/adr/0029-container-packaging-and-ci.md) | Container packaging, compose topology, CI gates |
| [0030](docs/adr/0030-core-test-strategy.md) | Core test strategy |
| [0031](docs/adr/0031-frontend-test-strategy.md) | Frontend test strategy |
| [0032](docs/adr/0032-integration-test-strategy.md) | Integration test strategy |
| [0033](docs/adr/0033-messaging-test-strategy.md) | Messaging test strategy |
| [0034](docs/adr/0034-coverage-gate.md) | Coverage gate on merged reports |
| [0035](docs/adr/0035-session-lock-and-email-change.md) | One lock per user for refresh tokens; e-mail change ends other sessions |
| [0040](docs/adr/0040-account-security.md) | E-mail confirmation, password reset, two-step verification, operator commands |
| [0036](docs/adr/0036-critical-detector-needs-no-data.md) | The critical-threshold detector runs on an empty window |
| [0037](docs/adr/0037-read-limits-and-placeholder-key.md) | Limits for reads and the export; the example signing key is refused |
| [0038](docs/adr/0038-retention.md) | Retention of report files and reminder keys |
| [0039](docs/adr/0039-hosting.md) | Hosting: on-demand demo now, a small EU VPS when a budget exists |
| [0040](docs/adr/0040-account-security.md) | E-mail confirmation, password reset, two-step verification, operator commands |
| [0041](docs/adr/0041-production-stack.md) | Production and demo stacks: TLS edge, least-privilege SQL logins, Express, pinned images |
| [0042](docs/adr/0042-operations.md) | Operations: versioned deployment and rollback, encrypted off-site backups, restore, alerts |
| [0043](docs/adr/0043-health-data-consent.md) | Explicit, versioned consent to processing health data |

## Testing and coverage

`dotnet test` runs the .NET suites (Docker is needed for SQL Server, RabbitMQ and Mailpit containers): domain rules, application handlers, detectors on deterministic seed scenarios, architecture rules and message-contract snapshots, T-SQL and HTTP integration tests (ADR 0032), and messaging tests for consumers, the report saga, the reminder job, the report PDF and log safety (ADR 0033). The frontend suites run with `npm test` and `npm run e2e` in `web/` (ADR 0031).

Line coverage on 2026-12-22, merged over all six .NET suites (721 tests) and measured separately for the web app (137 tests):

| Project | Lines covered | Line coverage |
|---|---|---|
| Domain | 857 / 868 | 98.7 % |
| Application | 1037 / 1067 | 97.2 % |
| Contracts | 32 / 32 | 100.0 % |
| Infrastructure | 2825 / 3090 | 91.4 % |
| Api | 680 / 726 | 93.7 % |
| Worker | 121 / 122 | 99.2 % |
| **Backend total** | 5552 / 5905 | **94.0 %** |
| **web** | – | **88.7 %** (branches 80.3 %) |

EF migrations, generated code, `Program.cs` wiring and the generated OpenAPI types are not counted. CI fails below 85 % overall, 90 % for Domain, and 85 % of lines or 75 % of branches for the web app ([ADR 0034](docs/adr/0034-coverage-gate.md)). To reproduce the backend table:

```powershell
dotnet test -c Release --collect "XPlat Code Coverage" --results-directory coverage    # start with an empty folder
node tools/coverage-gate/merge.mjs coverage
```

Which test covers which requirement is listed in [docs/traceability.md](docs/traceability.md).

## CI

[`.github/workflows/ci.yml`](.github/workflows/ci.yml) runs on every push to `main`, every pull request and weekly:

- **backend:** restore, build with warnings as errors, `dotnet test` with the coverage gate, and a vulnerable-package check that **fails** on any known vulnerability (direct or transitive);
- **frontend:** `npm ci`, lint, type check, build, tests with coverage thresholds, `npm audit --omit=dev` (fails on high/critical, lower severities are warnings);
- **e2e:** the Playwright scenario against the whole compose stack (not on pull requests);
- **secrets:** gitleaks over the full history;
- **images:** the three Docker images are built, not pushed;
- **stack:** the compose stack starts from `deploy/.env.example`, waits for every healthcheck and answers through the front door.

Permissions are read-only, actions are pinned by major version and Dependabot keeps NuGet, npm, Docker, compose and Actions current ([policy and rationale](docs/adr/0029-container-packaging-and-ci.md)).

## Privacy

Blood pressure is health data. This repository contains **synthetic data only**: the seed generator produces it deterministically, the screenshots above come from such an account, and real exports belong in the git-ignored `local-data/`. Logs hold identifiers, never measurement values or personal data; a redaction sink masks anything that slips through, and traces and metrics carry no values either. Per-user data can be exported and erased through the API; the registry of what is stored where is in [docs/privacy.md](docs/privacy.md). Report this kind of problem privately, see [SECURITY.md](SECURITY.md).

## Disclaimer

The information is indicative only. The application is not a medical device and is not intended for diagnosis. Consult a doctor for health decisions.

**Zastrzeżenie:** Informacje mają charakter orientacyjny. Aplikacja nie jest wyrobem medycznym i nie służy do diagnozy. Decyzje zdrowotne konsultuj z lekarzem.

## Built with Claude Code

This project was built with [Claude Code](https://claude.com/claude-code) as a deliberate way of working with AI-assisted development: a written specification, a per-session operating manual ([CLAUDE.md](CLAUDE.md)) with scope rules and a definition of done, small reviewed commits, an ADR for every non-obvious decision and manual verification evidence per session. The AI writes code inside those constraints; the design decisions, the review and the responsibility stay with the human owner.

## License

See [LICENSE](LICENSE). Third-party licenses of the dependencies are noted in the ADRs (for example QuestPDF Community License in ADR 0023, MassTransit 8.x Apache-2.0 in ADR 0018).
