# 0032 – Integration test strategy

- Status: accepted (S13b)

## What

`tests/BpBastion.IntegrationTests` runs the real schema, T-SQL objects and HTTP pipeline against SQL Server.

- **One SQL Server container per run** (`Testcontainers.MsSql`, MIT), one database, migrated by the Api's own
  `MigrateOnStartup`. Tests isolate themselves with a new `UserId`, not with a new database. The suite runs serially.
- **Real migrations**, so the embedded `CREATE OR ALTER` scripts are what gets tested.
- **The Api in memory** (`WebApplicationFactory`, `Microsoft.AspNetCore.Mvc.Testing`, MIT). MassTransit runs on its
  test harness with the EF bus outbox and no delivery service: messaging is not the subject here, but the outbox rows
  still commit with the data. The body-size test alone uses Kestrel, because the limit is a Kestrel setting.
- **Independent oracles**: `db/reference` expected values (computed in JavaScript), C# arithmetic over base-table rows,
  `TimeZoneInfo` against SQL Server's `AT TIME ZONE`, plus hand-computed DST pins.
- **N+1 guard**: SqlClient's diagnostic events see EF Core and Dapper alike. Each request must use the same, bounded
  number of commands for 10 and for 1000 sessions.
- **Query plans**: the commands captured from real requests are replayed with `SET STATISTICS XML ON`; a scan of a
  measurement table fails the test.
- **Performance smoke**: p95 is printed and asserted only against three times the NFR-PERF target.

## Why

SQL Server specifics (indexed view, temporal behaviour, `AT TIME ZONE`, unique indexes, plans) have no in-memory
substitute. A shared container keeps the suite under a minute.

## Alternatives

- Container per test or class: slower, and isolation by user is what production relies on anyway.
- EF in-memory or SQLite: would not execute the T-SQL under test.
- An EF `DbCommandInterceptor` for command counting: blind to Dapper.
- Comparing timings to the exact NFR targets: flaky on shared CI runners.

## Found while writing the tests

A request body over the limit got a 413 ProblemDetails without the `code` extension: the framework writes that
response itself, so the branch in the exception handler never ran. `Problems.Complete` now fills it through
`ProblemDetailsOptions.CustomizeProblemDetails`.
