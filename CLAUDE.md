# BP Bastion – operating manual

Home blood-pressure tracker (modular monolith, .NET 10, SQL Server, RabbitMQ). The spec is kept outside the repo; this file holds the working rules.

## Project rules

- **Language:** code, comments, logs, docs and commit messages in English. Chat with the owner in Polish.
- **Git:** one branch per session `feat/sNN-slug` from fresh main; small Conventional Commits; the author is the configured git user ONLY. NEVER add Co-Authored-By, "Generated with Claude" or any AI trailer/attribution. Merge into main with `--no-ff`, then delete the side branch (`git branch -d`) — pre-authorized by the owner. NEVER push, force-push, `reset --hard` or rebase shared branches without asking.
- **Secrets:** nothing secret in git, ever (.env, keys, tokens, connection strings with passwords, JWT keys, real health data). Only `.env.example` with placeholders. Before every commit run `git diff --cached --name-only` and grep the staged diff for secret patterns.
- **Tests:** test projects live in `tests/` (S13a onwards, ADR 0030); `dotnet test` must stay green. Still write testable code (`TimeProvider`, interfaces at boundaries, no static state).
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
3. A dated entry appended to `docs/progress-log.md` (what exists, decisions, open issues, how to run).
4. Commits in logical chunks.
5. Side branch merged into main (`--no-ff`) and deleted.
6. Final report in Polish: changed files, verification evidence, git state (branch, commit, merged yes/no), risks, then `## Pytania do Ciebie` only if there are questions.
7. Last line: "Gotowe. Wpisz /clear".

## Repository layout

`tools/` holds the synthetic seed generator (US-9, `docs/seeding.md`), the detector comparison and the coverage gate (ADR 0034). `deploy/docker/` and `web/Dockerfile` hold the image builds (ADR 0029).
`src/` Domain ← Application ← Infrastructure / Api / Worker; `Contracts` is referenced by Application, Infrastructure and Worker. `deploy/` holds docker-compose (infra) and `.env.example`. `docs/adr/` holds decision records.

## Known pitfalls

- MassTransit stays on 8.x (Apache-2.0); never bump it to 9.x, which is commercial (ADR 0018).
- Files in `db/migrations-sql/` are immutable once merged: put a change in a new file referenced by a new migration.
- The S04a statistics objects use `SCHEMABINDING`: a migration touching columns they read must drop and re-create them. `sqlcmd`/`bcp` writes need `-I`.
- On this Windows host connect to SQL Server through `127.0.0.1,1433`; `localhost,1433` times out.
- The consent version lives in the server, `web/src/lib/consent.ts`, `deploy/demo.ps1` and `verify_missing_slots.mjs`; change all of them together (ADR 0043).

## Progress log

Session history is in `docs/progress-log.md` (one dated entry per session, newest last). It is long: search it for the area you are changing (open issues, how to run) instead of reading it whole. Before starting a session, read its last entry.
