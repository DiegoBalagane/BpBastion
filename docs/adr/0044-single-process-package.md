# 0044. A single-process package for a free shared host

- Status: accepted
- Date: 2026-12-23
- Amends ADR 0039 (hosting).

## Context

The owner wants the app online for free, without their own computer, and accepts that it sleeps. ADR 0039 found no free
host for the compose stack. MonsterASP.NET has a free Windows plan with .NET 10 and one SQL Server database, no card:
256 MB RAM, 1 GB database, no e-mail ([plan](https://www.monsterasp.net/ASP.NET-Freehosting/), read through a search
summary on 2026-12-23). There is no RabbitMQ and no second process.

## Decision

`dotnet publish -p:BpSingleProcess=true` builds the Api with the Worker's source files compiled in. In that build:

- MassTransit uses its in-memory transport; the EF outbox, inbox, saga and Quartz store stay on SQL Server.
- no e-mail is sent (`Notifications:Disabled`);
- the ML.NET detectors are not registered;
- the Api serves the built web app from `wwwroot` with the nginx content security policy;
- registration stays closed; three demo accounts with synthetic data are created when `Demo:AccountPassword` is set.

The normal build is unchanged. `deploy/publish-lite.ps1` makes the package.

## Alternatives considered

- A frontend-only demo with faked answers: not the real application.
- Moving the Worker into a shared library used by both hosts: cleaner, but a large refactor for one demo.
- CloudAMQP instead of the in-memory bus: one more account, and the free web process still sleeps.

## Consequences

- Synthetic data only. Demo only: not a production deployment, and the rules of ADR 0039 for real people stay.
- A message delivered to memory and not yet consumed is lost when the process stops or recycles.
- Jobs (reminders, retention) run only while the site is awake.
- "Run analysis now" answers 202 and does nothing; the dead-letter replay does not work.
- Memory was 250 MB idle and 292 MB after one report on a Windows PC, above the plan's 256 MB. How the host measures and
  enforces the limit is unknown; the site may be restarted or stopped there.
- CI does not build this variant.
