# 0001. Modular monolith with two processes

- Status: accepted
- Date: 2026-12-19

## Context

The system has a synchronous core (recording measurements, analysis) and a few slow or unreliable side effects (e-mail, PDF rendering, scheduled jobs). It is built and operated by one person and must start locally with one command.

## Decision

One repository and one solution, split into layers: `Domain` ← `Application` ← `Infrastructure` / `Api` / `Worker`, with a logic-free `Contracts` project for integration messages. Two deployable processes: `Api` (HTTP) and `Worker` (message consumers, schedulers). Bounded contexts (Measurements, Analysis, Reporting, Notifications, Identity & Settings) are logical boundaries inside the monolith. Dependency rules are enforced by `ProjectReference` now and by architecture tests in the final session.

## Alternatives considered

- Microservices: operational overhead without a scaling or team-autonomy need.
- Single process (Api only): background work would compete with request handling and complicate restarts and retries.

## Consequences

Simple local setup and refactoring. Context boundaries rely on discipline and architecture tests, not on deployment boundaries. A context can be extracted later because cross-process communication already goes through messages.
