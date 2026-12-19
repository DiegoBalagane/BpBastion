# 0008. Disable invariant globalization mode

- Status: accepted
- Date: 2026-12-19

## Context

`Directory.Build.props` set `InvariantGlobalization=true` (S00). `Microsoft.Data.SqlClient` refuses to run in that mode (`NotSupportedException: Globalization Invariant Mode is not supported`), so the Api could not reach SQL Server. S01 also flagged IANA time-zone lookup as a risk in this mode.

## Decision

`InvariantGlobalization=false` for the whole solution. Container images for Api/Worker must provide ICU (the Debian-based `aspnet` images do; Alpine and chiseled images need `libicu`).

## Alternatives considered

- Keep invariant mode: impossible with SqlClient.
- Per-project override: the Worker will use SQL too; one global setting is simpler.

## Consequences

Slightly larger runtime footprint. Culture-sensitive code must still pass an explicit culture (analysers enforce this).
