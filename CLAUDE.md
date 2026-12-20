# BP Bastion – operating manual

Home blood-pressure tracker (modular monolith, .NET 10, SQL Server, RabbitMQ). The spec is kept outside the repo; this file holds the working rules.

## Project rules

- **Language:** code, comments, logs, docs and commit messages in English. Chat with the owner in Polish.
- **Git:** one branch per session `feat/sNN-slug` from fresh main; small Conventional Commits; the author is the configured git user ONLY. NEVER add Co-Authored-By, "Generated with Claude" or any AI trailer/attribution. Merge into main with `--no-ff`, then delete the side branch (`git branch -d`) — pre-authorized by the owner. NEVER push, force-push, `reset --hard` or rebase shared branches without asking.
- **Secrets:** nothing secret in git, ever (.env, keys, tokens, connection strings with passwords, JWT keys, real health data). Only `.env.example` with placeholders. Before every commit run `git diff --cached --name-only` and grep the staged diff for secret patterns.
- **Tests:** do NOT write test projects/tests until the final session (S13). Earlier sessions verify via `dotnet build`, running the stack in Docker, curl/.http requests and the browser. Still write testable code (`TimeProvider`, interfaces at boundaries, no static state).
- **Quality bar (senior .NET):** nullable enabled, async + `CancellationToken` everywhere, records/file-scoped namespaces, Result pattern for expected errors, ProblemDetails (RFC 9457), parameterized SQL only, every query filtered by the authenticated `UserId`, NO N+1 (project in SQL, `AsNoTracking` for reads, Dapper `QueryMultiple`, no queries in loops), no health data or PII in logs (IDs only), validation at the boundary, least privilege, no catch-and-swallow.
- **Scope discipline:** implement only what the current session lists; every abstraction must trace to a BR-*/NFR-* in the spec. Change only the code you must (diffs, no reformatting of untouched code). A change touching more than 2 files requires a 3-point plan first.
- **Dependencies:** pre-approved per session are the NuGet/npm packages the spec names for that session and the EF migrations that session needs. Any other new dependency or schema change → ask the owner first. Only free/open-source licenses are acceptable; check the license of every new dependency.
- **Questions:** ask the owner ONE short question when blocked on a key fact; do not write variants.
- **Per-user data:** any session that adds per-user data (tables, files, saga rows, outbox rows tied to a user) MUST extend `/api/me/export` and `/api/me` delete in the same session and add the table to the registry in `docs/privacy.md`.
- **Docs:** English; a short ADR in `docs/adr/` for every non-obvious decision (what, why, alternatives).

## Session protocol

Every session ends with:

1. `dotnet build -c Release` green with zero warnings (and `npm run build` if `web/` was touched).
2. Manual smoke verification with real evidence (command output / screenshot).
3. A dated entry appended to "Progress log" below (what exists, decisions, open issues, how to run).
4. Commits in logical chunks.
5. Side branch merged into main (`--no-ff`) and deleted.
6. Final report in Polish: changed files, verification evidence, git state (branch, commit, merged yes/no), risks, then `## Pytania do Ciebie` only if there are questions.
7. Last line: "Gotowe. Wpisz /clear".

## Repository layout

`tools/` holds the synthetic seed generator (US-9, `docs/seeding.md`).
`src/` Domain ← Application ← Infrastructure / Api / Worker; `Contracts` is referenced by Application, Infrastructure and Worker. `deploy/` holds docker-compose (infra) and `.env.example`. `docs/adr/` holds decision records.

## Progress log

<!-- Append one dated entry per session, newest last. -->

### 2026-12-19 – S00 bootstrap

- **Exists:** `BpBastion.slnx` with six `src/` projects (Domain, Application, Infrastructure, Contracts, Api, Worker) wired per the dependency rules; `Directory.Build.props` (net10.0, nullable, warnings as errors), central package management, `.editorconfig`, `global.json` (SDK 10.0.400); CI workflow (restore, build, test); `deploy/docker-compose.yml` with mssql, rabbitmq, mailpit, aspire-dashboard (all with healthchecks); ADRs 0000–0002.
- **Decisions:** ports bound to loopback; Aspire Dashboard image extended with busybox for its healthcheck (ADR 0002); no test projects until S13.
- **Open issues:** none. Compose images use floating tags.
- **How to run:** `dotnet build -c Release`; `cp deploy/.env.example deploy/.env` (fill in), then `docker compose -f deploy/docker-compose.yml --env-file deploy/.env up -d`.

### 2026-12-19 – S01 domain

- **Exists:** `BpBastion.Domain` (BCL only, no package/project references): `Common` (Result/Error/ErrorType, AggregateRoot with domain events, UserId); `Measurements` (aggregate `MeasurementDay` with `RecordReading`/`CorrectReading`/`RemoveReading`, `MeasurementSession`, `Reading`, VOs `BloodPressure`, `Pulse`, `ReadingNote`, `ReadingValues`, `BloodPressureAverage`, `Slot`, `PlausibleRanges`, events `ReadingRecorded/Corrected/Removed`, `MeasurementErrors`); `Settings` (`ThresholdProfile`, `ThresholdErrors`); `Analysis` (`BloodPressureClassifier` for BR-5/BR-7, `ReadingClassification`, anomaly model and `IAnomalyDetector` contract with `MinimumData`/`DetectionOutcome.InsufficientData`, no detectors yet).
- **Decisions:** ADR 0003 (aggregate gets UTC instant + `TimeProvider` + resolved `TimeZoneInfo`; Application resolves IANA ids), ADR 0004 (averages computed, exact decimal; day average = mean of all readings; RowVersion is an Infrastructure shadow property), ADR 0005 (stable `context.snake_case` error codes, Validation/NotFound/Conflict → 400/404/409). IDs are Guid v7 from `TimeProvider`.
- **Open issues:** BR-6 (protocol window, completeness) lives in T-SQL statistics, not in the Domain. BR-7 critical values await physician confirmation. `InvariantGlobalization=true` may break IANA lookup on Windows hosts (Linux containers fine) — verify when Settings resolves zones. Behaviour was verified with a throwaway console check (35 cases, deleted); real tests in S13.
- **How to run:** `dotnet build -c Release`.

### 2026-12-19 – S02 persistence

- **Exists:** `BpDbContext` (schema `bp`) with per-type Fluent configurations for `MeasurementDay`, `MeasurementSession`, `Reading`, `UserSettings`, `ThresholdProfile`; `bp.Reading` is a system-versioned temporal table (`bp.ReadingHistory`); unique `(UserId, LocalDate)` and `(DayId, Slot)`, covering `IX_Reading_SessionId`, `RowVersion`, check constraints for BR-1/BR-2. Ports in Application: `IMeasurementDayRepository`, `IUnitOfWork`, `IDomainEventDispatcher`, `IDomainEventListener<T>`. Infrastructure: `MeasurementDayRepository` (one query), `EfUnitOfWork` (events dispatched after commit), `InProcessDomainEventDispatcher`, `AddInfrastructure(IConfiguration)`, `MigrateDatabaseAsync` (called by Api only in Development), migration `InitialCreate`. Domain additions: `IAggregateRoot`, minimal `UserSettings` aggregate, private parameterless constructors for ORM rehydration.
- **Decisions:** ADR 0006 (mapping, single-query loading instead of `AsSplitQuery`, `Ordinal`, RowVersion touch for child-only changes, hand-written covering index), ADR 0007 (in-process dispatch), ADR 0008 (`InvariantGlobalization=false`, SqlClient requires ICU). Transitive pin `System.Security.Cryptography.Pkcs` 10.0.16 (EF Design pulled a vulnerable 9.0.11, NU1902/NU1903). Generated migrations are excluded from analysers in `.editorconfig`.
- **Open issues:** two concurrent inserts of the same new day surface as a unique-index `DbUpdateException` (Application must map it and `DbUpdateConcurrencyException` to 409). In-process events are not durable until the outbox session. The app connects as `sa` in dev (needs DDL for auto-migration); production needs a least-privilege login and a deploy-time migration. `localhost,1433` timed out on this Windows host while `127.0.0.1,1433` worked.
- **How to run:** `docker compose -f deploy/docker-compose.yml --env-file deploy/.env up -d mssql`; set `ConnectionStrings__BpBastion` (see `deploy/.env.example`; use `127.0.0.1`) via environment or user-secrets; `ASPNETCORE_ENVIRONMENT=Development dotnet run --project src/BpBastion.Api` applies the migration. New migration: `dotnet ef migrations add <Name> -p src/BpBastion.Infrastructure -o Persistence/Migrations`.

### 2026-12-19 – S03 write API

- **Exists:** Application handlers (plain classes, registered in `Program.cs`): `RecordReadingHandler`, `CorrectReadingHandler`, `RemoveReadingHandler`, `GetDayHandler` (slot status `missing`/`done`/`overdue` per BR-12 from the user's zone, slot times and grace; defaults Europe/Warsaw, 07:00, 20:00, 2 h via `IUserSettingsReader`); `ConcurrencyConflictException`; repository `GetByUserAndReadingIdAsync` (owner-scoped) and untracked `FindReadOnlyAsync`. Api: `POST /api/readings`, `PUT|DELETE /api/readings/{id}`, `GET /api/days/{date}`, OpenAPI at `/openapi/v1.json` (Development), `DevAuth` scheme (Development only), global `IExceptionHandler`, security headers, HSTS, CORS from config, 16 KiB body cap, per-user write rate limit, strict JSON binding. `api.http` holds the smoke requests.
- **Decisions:** ADR 0009 (dev auth, fail-closed outside Development, 404 instead of 403 for foreign readings), ADR 0010 (error mapping, log policy, hardening, how a reading's timestamp is derived). New package: `Microsoft.AspNetCore.OpenApi` 10.0.12 (MIT).
- **Open issues:** `PUT` replaces all values (an omitted pulse/note clears it). Oversized bodies get a ProblemDetails without the `code` extension. Rate limiter is in-memory (single instance). `AllowedHosts` is still `*` — set it per deployment. Logs hold no stacks by design (ADR 0010); revisit with S11 tracing.
- **How to run:** as in S02, then `DevAuth:UserId` comes from `appsettings.Development.json`; send `Authorization: DevAuth` (see `api.http`). Second user: start another instance with `--no-launch-profile`, `ASPNETCORE_URLS=http://127.0.0.1:5104` and `DevAuth__UserId=<other guid>`.

### 2026-12-19 – S05a seed generator

- **Exists:** `tools/BpBastion.SeedGenerator` (pure deterministic `ScenarioGenerator`, 7 scenarios x 90 days x 2 slots x 2 readings, own SplitMix64/Box-Muller PRNG, canonical CSV, CLI with print and `--api` modes; references Domain only). Api: `POST /api/dev/seed?scenario=[&user=]` (Development only; elsewhere `/api/dev/*` is an anonymous 404), `DevSeedService` replaces the dev user's data through `RecordReadingHandler` in one transaction. Application ports `ITransactionRunner`, `IMeasurementDataPurger` with Infrastructure implementations. `docs/seeding.md`, ADR 0011, `api.http` request.
- **Decisions:** ADR 0011 (endpoint instead of per-reading HTTP because of the 30/min write limiter; 404 stub for Production; `user` guard). No migrations (S04a owns them), no tests (S13).
- **Open issues:** seeded readings are stamped at slot time, so the CSV minute offsets are not stored. In-process events fire before the seeding transaction commits (revisit with the outbox). The API's `GET /api/history` does not exist yet; data is checked via `GET /api/days/{date}`. Merge with S04a may conflict in this log and in ADR numbering (0011).
- **How to run:** start the Development API as in S03, then `dotnet run --project tools/BpBastion.SeedGenerator -- --scenario level-shift --user <DevAuth:UserId> --api http://localhost:5103`; offline CSV with `--end yyyy-MM-dd --out file.csv`.

### 2026-12-19 – S04a T-SQL statistics

- **Exists:** `db/migrations-sql/` (idempotent `CREATE OR ALTER`): indexed view `bp.vw_SessionTotals` (unique clustered `(UserId, LocalDate, Slot)`), `bp.vw_SessionAverage`, `bp.vw_DailyStats`, `bp.vw_Rolling`, inline TVFs `bp.fn_ProtocolWindow`, `bp.fn_VariabilityIndices`, `bp.fn_Percentiles`; `down/S04a_drop_stats_objects.sql`. Deployed by migration `StatisticsObjects` from embedded resources (`SqlScripts.Read`, logical name `BpBastion.Sql.<relative path>`). `db/reference/`: `generate.mjs` (dataset + independently computed expected values), `01_dataset.sql`, `02_expected.sql`, `03_compare.sql` (PASS/FAIL, THROW on failure), `perf/` 5-year dataset and plan queries.
- **Decisions:** ADR 0012 (first day WITH DATA excluded, window `[@From, @From+6]`, completeness = min(readings, 2) per session over 7 days / 28, `IsPreliminary` < 12 readings, ARV over consecutive days with data, BR-8 gate returns `InsufficientData` + NULLs, rolling = last 7 measured days with `RollingSpanDays`). ADR 0013 (direct joins scanned `Session`/`Reading`; indexed view gives one clustered seek, 4–5 reads for 30 days, 42–49 for 5 years, no scans).
- **Open issues:** `SCHEMABINDING` means migrations touching view columns must drop/re-create the S04a objects. DML needs indexed-view SET options (SqlClient fine; `sqlcmd`/`bcp` need `-I`). SQL files are immutable once merged: a change goes into a new file referenced by a new migration. No 30-day protocol window yet (only spec's 7-day TVF). `usp_GetDoctorReportData`/`usp_GetMissingSlots` and Dapper readers come in later sessions.
- **How to run:** migrations as in S02 (the Api applies them in Development). Reference check: see `db/reference/README.md` (run 01–03 on one connection against a migrated non-production database; expect six PASS lines).

### 2026-12-19 – S04b read API

- **Exists:** Application `Statistics/` (ports `IHistoryQuery`, `IStatsQuery`, record read models, `StatsLimits`, `StatsErrors`, three handlers); Infrastructure `Persistence/Reads/` (scoped `ReadConnectionFactory`, Dapper `HistoryQuery`, `StatsQuery`); Api `GET /api/history`, `GET /api/stats/summary`, `GET /api/stats/variability` (`from`,`to` required), `Stats:MaxRangeDays` (1827). New package: Dapper 2.1.100 (Apache-2.0). `db/reference/perf/20_read_api_load.ps1` is the load loop.
- **Decisions:** ADR 0014 (one `QueryMultiple` batch per endpoint, 30-day home average repeated inline from `fn_ProtocolWindow` rules because S04a is frozen, class distribution over daily means, variability always 200 with `missingDays`, values `CAST` to 2 decimals at the outermost SELECT). `Cache-Control` is now `private, no-store` on every response.
- **Measured (Release, local SQL Server 2022 in Docker, one user with 5 years = 3,652 sessions, 10 users in the tables, 300 sequential requests after warm-up, p95 ms; 5y range / 30d range / random range):** summary 116.7 / 6.7 / 95.6; variability 10.0 / 3.1 / 8.9; history 33.8 / 19.0 / 28.8 (5y history = 738 KB). All under the 300 ms target. One `sp_executesql` per request, confirmed with an Extended Events session (`rpc_completed`, `sql_batch_completed`) filtered to application name `BpBastion.Read`.
- **Checked against S04a fixtures through the API:** percentiles 122.4 / 129 / 138.3, ARV 7.61 and the 5-day `insufficientData` case from ADR 0012; the inline 30-day CTE with a 7-day window equals `fn_ProtocolWindow` on six user/anchor pairs. Another user's data is invisible (same range, only that user's 10 days).
- **Open issues:** the 30-day SQL is a copy of the S04a rules and must follow ADR 0012 by hand (move into a function in a new SQL file if reused). Dapper reads have no retry strategy. Summary `range` and class distribution have no S13 reference values yet. Alerts and "protocol window anchored at the range start" are not in this session.
- **How to run:** as in S03; load data with `db/reference/perf/10_perf_dataset.sql` (run the API as `DevAuth__UserId=33333333-0000-0000-0000-000000000001`) or the seed endpoint, then see `api.http` or `pwsh db/reference/perf/20_read_api_load.ps1`.

### 2026-12-19 – S05b rule detectors and alerts

- **Exists:** Domain `Analysis/`: `Alert` aggregate (+ `AlertId`, `AlertStatus`, dedup key), `CriticalThresholdDetector`, `ElevatedStreakDetector`, `JumpVsBaselineDetector`, Polish `AnomalyTemplates`, `AnalysisService`, port `IMeasurementHistory`, `AnalysisOptions` (section `Analysis`). Application `Analysis/`: `RunAnalysisHandler`, `AnalysisEventListener` (ReadingRecorded/Corrected/Removed), `AnalysisGate`, `ListAlertsHandler`, `AcknowledgeAlertHandler`, `IAlertRepository`, `AlertView`. Infrastructure: `bp.Alert` mapping + migration `AlertTable` (unique `UX_Alert_DedupKey`), `AlertRepository` (idempotent insert), Dapper `MeasurementHistory` (one batch). Api: `GET /api/alerts?status=`, `POST /api/alerts/{id}/acknowledge`; the dev seed now returns `alertsRaised`.
- **Decisions:** ADR 0015. Detectors report all findings in the loaded window, so any trigger gives the same alerts; streak alerts once per run; jump on systolic with an SD floor of 2 mmHg; seed suspends the listener and analyses after commit; seed purge also deletes alerts. No new packages.
- **Verified (dev seed, 90 days):** stable 4 jump (chance tail of the 2.5-sigma rule); single-spike jump on 2026-11-21 (+2 chance); critical-reading 1 Critical on 2026-11-29 + jump; rising-trend 6 streak + 3 jump; level-shift 1 streak + 6 jump around 2026-11-04; high-variability 10 streak + 4 jump. A no-op correction adds nothing; correcting a reading to 190/100 raises a new Critical; foreign alert id -> 404; no values in logs.
- **S05c amendment (2026-12-19):** jump needs also `MinimumAbsoluteDeviation` (15 mmHg) so `stable` gives 0 alerts; new status `Superseded` withdraws an Open alert that a later analysis no longer finds (corrections/removals), reopens it if found again (migration `AlertSuperseded`, ADR 0015 amendment).
- **Open issues:** the in-process analysis runs after the commit, so its failure is a 500 with the reading stored; three parallel seeds of one user made one fail in the purge `DELETE` (cause not analysed, dev-only); `missing-slot` (Quartz), ML detectors, `AlertRaised` message and the detector-comparison endpoint come later.
- **How to run:** as in S03; seed a scenario, then `GET /api/alerts` (see `api.http`). Options: `Analysis:ElevatedStreak:Length`, `Analysis:JumpVsBaseline:{BaselineDays,MinimumSessions,ZScoreThreshold,MinimumStandardDeviation}`.

### 2026-12-20 – S10a identity, settings, GDPR

- **Exists:** ASP.NET Core Identity in `BpDbContext` (schema `auth`, seeded `Admin` role, policy `Admin`), `AccountService` (register, login, rotating refresh tokens stored as SHA-256 with family reuse detection, lockout, uniform errors), JWT issuing/validation in the Api (`Jwt` options validated at startup, per-request security-stamp check), `/api/auth/{register,login,refresh,logout}` with HttpOnly/Secure/SameSite=Strict cookie + `X-BP-CSRF` header, per-IP auth rate limit, `GET|PUT /api/settings` (IANA zone, slots, grace, threshold safe bounds, reminder opt-out, display name, e-mail), `GET /api/me/export` (streamed), `DELETE /api/me` (password re-auth, one transaction). `docs/privacy.md` registry.
- **Decisions:** ADR 0016 (auth), ADR 0017 (BR-14 history moved from system versioning to trigger-kept `bp.ReadingRevision` because schema-bound views block `SYSTEM_VERSIONING = OFF`; `bp.Reading.UserId` added; migration `IdentityAndErasure` is irreversible). New packages (MIT): Identity.EntityFrameworkCore, Authentication.JwtBearer 10.0.16; EF Core and Bcl.Cryptography bumped/pinned to 10.0.16 (NU1902/NU1903).
- **Open issues:** no e-mail confirmation or password reset; DevAuth stays on in Development (`DevAuth:Enabled`); granting `Admin` is a manual SQL step; forwarded headers not configured for the IP rate limit; access tokens outlive logout by up to 10 min; saved thresholds are not yet consumed by the detectors; `TimeOnly` is exchanged as `HH:mm:ss`.
- **How to run:** as in S03 plus `Jwt:SigningKey` (>= 32 bytes; optional in Development) via env or user-secrets; register at `POST /api/auth/register`, log in, send `Authorization: Bearer <token>`.

### 2026-12-20 – S10b frontend foundation

- **Exists:** `web/` (React 19, TypeScript strict, Vite 8, React Router 8, TanStack Query, CSS Modules + tokens). Design brief `web/DESIGN.md` (audience, type scale, WCAG-checked light/dark tokens, colorblind-safe status glyphs, focus, motion). App shell: skip-link, landmarks, nav (Dziś, Historia, Alerty, Raporty, Ustawienia), theme selector (system/light/dark), disclaimer footer on every page including the error fallback, route-change focus + document titles. Polish strings in `src/i18n/pl.ts`. Auth screens (login/register, register then auto-login) wired to S10a: access token in memory only, silent refresh from the HttpOnly cookie (on load, before expiry, on 401 with one retry; Web Lock across tabs), protected routes, `ErrorBoundary` + `RouteError`, ProblemDetails `code`/status mapped to Polish. Typed client from OpenAPI (`openapi-typescript` + `openapi-fetch`), `npm run api:gen`, generated files committed. Scripts: build, lint, typecheck, format.
- **Decisions:** documented in `web/README.md` and `web/DESIGN.md` (no ADR file, this session was limited to `web/`): same-origin `/api` via Vite proxy, no CORS; generated client committed; ESLint 9 + TypeScript 5.9 pins; lint bans `dangerouslySetInnerHTML` and `localStorage` (except theme); no inline styles for a strict CSP. New packages (all MIT): react, react-dom, react-router, @tanstack/react-query, openapi-fetch, plus dev tooling (vite, eslint stack, prettier, openapi-typescript).
- **Open issues:** `openapi-fetch` is a companion of the pre-approved `openapi-typescript`, not named in the brief. The OpenAPI snapshot lacks the ProblemDetails `code` extension (read from the body untyped). No e-mail confirmation/reset UI (backend has none). Production CSP and hosting of `dist/` come in S12. Silent-refresh 401 on the login page shows as one console network error (expected). Tests in S13.
- **How to run:** Api as in S03/S10a, then `cd web; npm ci; npm run dev` (http://localhost:5173). Refresh the client after backend changes: `API_URL=http://127.0.0.1:5103 npm run api:gen -- --fetch`.
