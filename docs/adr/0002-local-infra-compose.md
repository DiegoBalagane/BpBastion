# 0002. Local infrastructure via Docker Compose

- Status: accepted
- Date: 2026-12-19

## Context

Stage 0 needs SQL Server 2022 Developer, RabbitMQ, Mailpit and the Aspire Dashboard locally, each with a healthcheck, secrets outside git and no exposure beyond the developer machine.

## Decision

`deploy/docker-compose.yml` runs the four services with ports bound to `127.0.0.1`. Secrets use `${VAR:?}` from the gitignored `deploy/.env`; `deploy/.env.example` holds placeholders. The upstream Aspire Dashboard image is distroless, so a thin `deploy/aspire-dashboard/Dockerfile` adds a static busybox binary used only by the healthcheck. The dashboard runs with anonymous access, acceptable only because it is loopback-bound.

## Alternatives considered

- No healthcheck for the dashboard: breaks `depends_on: service_healthy` for later services.
- Separate probe container: cannot check another container's process health.

## Consequences

The dashboard image is built locally (small layer on top of the upstream image). Images follow floating tags; pin digests if reproducibility becomes a concern.
