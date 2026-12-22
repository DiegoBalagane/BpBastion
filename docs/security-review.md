# Security and query review

Result of the S13e audit (2026-12-22): what protects each endpoint, how many database commands each path needs, and the
security checklist with evidence. Update the tables when an endpoint or a query is added.

## Endpoints

The user id always comes from the authenticated principal, never from the route, query or body. The default and the
fallback policy both require an authenticated user (`AuthSetup.cs:94`), so a new endpoint without any annotation is closed.
`EveryEndpointNotMarkedAnonymous_Answers401WithoutCredentials` walks the real route table and checks that.

Every authenticated `GET` is also counted by a global limit, 300 per minute and user (`ApiHardening.cs`, ADR 0037);
the "Rate limit" column lists what applies on top of it.

| Endpoint | Access | Ownership check | Rate limit |
|---|---|---|---|
| `POST /api/readings` | user | aggregate loaded by user and date, `MeasurementDayRepository.cs:16` | writes, 30/min/user |
| `PUT`, `DELETE /api/readings/{id}` | user | `MeasurementDayRepository.cs:24`; foreign id → 404 | writes |
| `GET /api/days/{date}` | user | `MeasurementDayRepository.cs:32` | – |
| `GET /api/history` | user | `HistoryQuery.cs:27`, `HistoryQuery.cs:38` | – |
| `GET /api/stats/summary` | user | every statement, `StatsQuery.cs:33`–`133` | – |
| `GET /api/stats/variability` | user | `StatsQuery.cs:146` | – |
| `GET /api/alerts` | user | `AlertRepository.cs:26` | – |
| `POST /api/alerts/{id}/acknowledge` | user | `AlertRepository.cs:18`; foreign id → 404 | writes |
| `GET /api/analysis/detector-comparison` | user | `AlertRepository.cs:47` | – |
| `POST /api/analysis/run` | user | message carries the caller's id | 3 per 10 min/user |
| `POST /api/reports` | user | an id owned by somebody else → 409, `ReportRequests.cs:145` | writes |
| `GET /api/reports`, `GET /api/reports/{id}` | user | `ReportRequests.cs:99`, `ReportRequests.cs:65` | – |
| `GET /api/reports/{id}/download` | user | `ReportRequests.cs:134`; file path under the caller's folder, `LocalReportStorage.cs` | – |
| `GET`, `PUT /api/settings` | user | keyed by the caller's id; an e-mail change needs the password | `PUT`: writes |
| `GET /api/me/export` | user | every statement in `UserDataExporter.cs` | 5 per 10 min/user |
| `DELETE /api/me` | user + password | caller's id | auth, 10/min/address |
| `POST /api/auth/register`, `login`, `refresh`, `logout` | anonymous | `refresh` and `logout`: cookie plus `X-BP-CSRF` header; `register` only with `Registration:Enabled` | auth |
| `POST /api/auth/confirm-email`, `reset-password` | anonymous | single-use token from the e-mail (confirm also needs the password) | auth |
| `POST /api/auth/resend-confirmation`, `forgot-password` | anonymous | same answer for any address; 5 mails per account and hour | auth |
| `GET /api/auth/config` | anonymous | returns one flag | none |
| `GET /api/me/mfa`, `POST /api/me/mfa/*` | signed in | own account only; setup and disable need the password | auth (POST), reads (GET) |
| `POST /api/admin/queues/{queue}/replay` | role `Admin` | queue allowlist | 5/min/admin |
| `POST /api/dev/seed` | user, Development only | configured development user only | writes |
| `/api/dev/*` outside Development | anonymous | always 404 | – |
| `/openapi/v1.json` | anonymous, Development only | no user data | – |
| `/health/live`, `/health/ready` | anonymous | a bare status word outside Development, details for `Admin`; nginx answers 404 | – |

## Queries

No path runs a query per row. `Request_UsesTheSameBoundedNumberOfCommands_For10And1000Sessions` counts the commands of the
request paths with 10 and with 1,000 sessions and expects the same number; the others were counted by reading the code.

| Path | Commands (without the token check) | Grows with |
|---|---|---|
| Record, correct, remove a reading | one aggregate load, one save, then the analysis (settings and sessions in one batch, alert lookup, insert batch, reconcile) | nothing; the analysis window is bounded |
| Day | aggregate + settings | nothing |
| History, summary, variability | one batch each | rows of the range, at most `Stats:MaxRangeDays` |
| Alerts, detector comparison, report list | one | limited list or grouped rows |
| Export | seven fixed statements, streamed | rows of the user |
| Missing-slot job (every minute) | one procedure, one save | users; a set-based scan of all accounts |
| Nightly ML batch | one aggregate query, one save per 200 users | users / 200 |
| ML analysis, report steps, notification consumers | a fixed number per message | nothing |
| Every authenticated request | one projected query for the security stamp | nothing |
| Refresh, logout, e-mail change | a transaction with a per-user application lock (ADR 0035) | nothing |
| Daily retention job | per batch of 200 reports one query and one delete, plus one delete of reminder keys | expired reports / 200 |

The one place that can insert row by row is `AlertRepository.TryInsertAsync` after a lost race on the unique key; it is
bounded by the findings of one run.

## Checklist

| # | Point | Status | Evidence |
|---|---|---|---|
| 1 | No secrets or `.env` in the repository | done | `git ls-files` holds only `deploy/.env.example`; `.gitignore:430`; `appsettings*.json` have no passwords or keys |
| 2 | Only public values in the web bundle | done | no `VITE_*` variable is read in `web/src` |
| 3 | Required settings validated at start, no default secrets | done | `JwtOptions.cs` (also refuses the placeholder of `.env.example`); `:?` guards in `docker-compose.yml:11`; `InProduction_AnUnsafeTokenConfiguration_StopsTheHost` |
| 4 | Git history | done | gitleaks 8.28.0 over 128 commits: no leaks; repeated in CI |
| 5 | Queries filtered by the token's user | done | table above; `OtherUser_SeesNothingOfTheOwnersDataInAnyReadEndpoint` |
| 6 | Roles enforced on the server | done | `AdminMessagingEndpoints.cs:17`, `AdminEndpoint_ForAnOrdinaryUser_IsForbidden` |
| 7 | Admin endpoints need the role, no fallback | done | same as 6 |
| 8 | No IDOR or id enumeration | done | GUID ids, foreign ids look like unknown ones (404); `OtherUser_CannotCorrectOrRemoveAReading`, `OtherUser_CannotSeeDownloadOrHijackAReport` |
| 9 | Connection string from the environment, least privilege, private database | **partly** | environment only; SQL Server on an internal network, `docker-compose.yml:155`. The local stack still uses `sa` and `TrustServerCertificate` (ADR 0029): a real deployment needs its own login and a certificate |
| 10 | Password hashing, no passwords in logs | done | ASP.NET Core Identity PBKDF2-HMAC-SHA512, 210,000 iterations (`DependencyInjection.cs:101`), the OWASP figure for this algorithm, instead of BCrypt; `RecordAlertReportAndDownload_LogNoHealthDataNotesTokensOrAddresses` |
| 11 | Same password rules on server and client | done | server decides (`AccountErrors.cs:41`, 12–128 characters, 5 distinct); the client shows the same rule as a hint |
| 12 | Token storage | done | access token in memory; refresh token in an `HttpOnly`, `Secure`, `SameSite=Strict` cookie (`AuthEndpoints.cs:54`), stored as SHA-256; `Login_SetsAHardenedRefreshCookie` |
| 13 | E-mail verification | **to do** | none; an address is trusted as typed. Needed before a public deployment, because alerts and reports go there |
| 14 | Server-side validation | done | strict JSON binding, value objects and handlers; `Register_InvalidInput_IsRejectedWithItsCode`, `Read_InvalidQuery_IsAProblem` |
| 15 | No raw SQL with untrusted data | done | no `FromSqlRaw`, `ExecuteSqlRaw` or `SqlQueryRaw` in `src`; Dapper with parameters only |
| 16 | No `dangerouslySetInnerHTML` | done | forbidden by `web/eslint.config.js:27`; e-mail bodies HTML-encode user text |
| 17 | Uploads | n/a | there are none; generated files: `Open_KeyThatIsNotAReportId_FindsNothing` |
| 18 | Webhooks | n/a | there are none |
| 19 | Rate limiting | **partly** | table above; `Login_OverThePerAddressLimit_Gets429`, `Reads_OverTheLimit_Get429_PerUser_AndWritesDoNotCount`, lockout after 5 failures `FiveWrongPasswords_LockTheAccount_IncludingItsOpenSession`. Counters are per process |
| 20 | CORS | done | exact configured origins, none by default (`ApiHardening.cs:45`) |
| 21 | Security headers | done | `ApiHardening.cs:129`, `web/nginx/security-headers.inc`; `Responses_CarryTheSecurityHeaders_AlsoOnErrors`. HSTS takes effect only behind TLS, which the local stack does not have |
| 22 | No development features in Production | done | `OutsideDevelopment_TheDevSurfaceDoesNotExist_AndDevAuthCannotBeSwitchedOn`, `UnexpectedException_Is500_WithoutAnythingFromTheException`; no source maps (`vite.config.ts:13`) |
| 23 | No request bodies in logs | done | 17 log templates hold ids and counts; `RedactingSink.cs` as a second line |
| 24 | No dotfiles or secrets in images | done | `.dockerignore:14`; multi-stage builds, non-root (`api.Dockerfile:40`), read-only root file system (`docker-compose.yml:21`) |
| 25 | Vulnerable packages | done | `dotnet list package --vulnerable --include-transitive` and `npm audit`: none on 2026-12-22; both are CI gates |
| 26 | Unused packages | done | the unreferenced `Microsoft.Extensions.Hosting` version entry was removed (S14) |
