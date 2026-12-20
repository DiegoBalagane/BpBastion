# 0030 – Core test strategy (S13a)

## Status
Accepted (2026-12-20)

## Context
S13 is the first session allowed to write tests (CLAUDE.md). S13a covers Domain, Application, the detectors and the architecture rules; SQL, API, messaging and frontend tests follow in S13b–S13d.

## Decision
- **Projects** under `tests/`: `BpBastion.Domain.Tests`, `BpBastion.Application.Tests`, `BpBastion.Detectors.Tests`, `BpBastion.ArchitectureTests`. Shared helper `tests/Shared/FakeClock.cs` is compiled into each (one `TimeProvider`, no ambient clock).
- **Stack:** xunit 2.9 (Apache-2.0), Shouldly (BSD-3-Clause; FluentAssertions is commercial), NSubstitute (BSD-3-Clause; only for ports where a hand-written fake would be longer than the test, e.g. `IAccountService`), NetArchTest.Rules (MIT), coverlet.collector (MIT), Microsoft.NET.Test.Sdk (MIT). Mono.Cecil (MIT) comes transitively with NetArchTest and is used to scan IL.
- **Separate Detectors project:** the real ML.NET scorer lives in Infrastructure (`MlNetStreamScorer`, internal). Domain tests cover detector orchestration with a scripted `IStreamScorer`; scenario tests with seeded `SeedGenerator` data and the real scorer need Infrastructure, so they live in their own project instead of making Domain.Tests reference it. Infrastructure gets `InternalsVisibleTo BpBastion.Detectors.Tests` (no behaviour change).
- **Determinism:** time zones in Domain tests are a custom fixed-offset zone; Application tests use `Europe/Warsaw` (the product default). ML assertions are about day positions within a tolerance, never scores.
- **Architecture rules** check both the csproj (declared references) and the compiled assemblies (referenced assemblies, type dependencies). The ban on `DateTime.Now/UtcNow/Today` and `DateTimeOffset.Now/UtcNow` in Domain and Application scans IL with Cecil, with a self-check that the scanner detects a known offender.

## Alternatives
- FluentAssertions: rejected (commercial licence since v8).
- Mocking everything with NSubstitute: rejected; in-memory fakes of repositories enforce per-user scoping like the real ones and keep tests about behaviour.
- Reference Infrastructure from Domain.Tests: rejected (would blur the layer rule that the tests themselves enforce).
