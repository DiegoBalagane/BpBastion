# 0029. Container packaging, compose topology and CI gates

- Status: accepted
- Date: 2026-12-20

## Context

S12 packages the three processes (Api, Worker, web) and wires them into the existing compose file (NFR-OPS: one command brings the whole stack up; migrations run automatically in dev) and CI (NFR-CI: build, tests with Testcontainers, frontend lint, image builds).

## Decision

**Images.** Multi-stage builds with pinned patch tags (`sdk:10.0.400-noble`, `aspnet:10.0.16-noble`, `node:24.15-alpine`, `nginx-unprivileged:1.31-alpine`). The Api and Worker restore and publish for the image's own architecture (`-r linux-x64|linux-arm64`, framework-dependent), which cut each image from about 1.0 GB to about 0.6 GB on disk (measured) by dropping the other platforms' ML.NET/QuestPDF native libraries. They run as the image's `app` user (uid 1654), the web image as `nginx` (uid 101); the root filesystem is read-only with a `tmpfs` `/tmp`, all capabilities dropped, `no-new-privileges`. The Ubuntu (not chiseled) runtime is used because QuestPDF needs `libfontconfig1` and ML.NET needs `libgomp1`; only these two packages are added, to the Worker only. The .NET images have no curl, so the healthchecks open the socket from `bash` (`/dev/tcp`) and check for `200` on `/health/ready` (SQL Server, RabbitMQ, bus, report storage). No secret is baked into any image: configuration is environment only.

**Environment.** Containers run `Production`. Three behaviours that used to hang on "is Development" became explicit settings so a production-like container can still do them locally: `Database:MigrateOnStartup` (default = Development; compose sets it, the Worker starts after the Api is healthy so the schema exists), `Hosting:RedirectToHttps` (default = not Development; compose turns it off because TLS terminates in front of the stack) and `ForwardedHeaders:TrustedNetwork` (unset = forwarded headers ignored). `BP_ENVIRONMENT=Development` is an opt-in for demos (seed endpoint, OpenAPI); it is documented as loopback-only.

**Front door.** nginx serves the SPA and reverse-proxies `/api` to the Api on one origin, so the HttpOnly `SameSite=Strict` refresh cookie (path `/api/auth`) works without CORS. It sets a strict CSP (`default-src 'none'`, scripts, styles, fonts, images and `connect-src` from `'self'`, no inline script or style), `nosniff`, `no-referrer`, a restrictive `Permissions-Policy`, COOP/CORP and `frame-ancestors 'none'`. `X-Forwarded-For` is overwritten with the peer address, never appended, and the Api trusts it only from the web container's fixed address (`/32`), so a client cannot spoof its rate-limit key. `/health*` and `/openapi*` are not routed through the proxy. HSTS is not sent: the stack speaks HTTP on loopback; the TLS terminator in front of a real deployment adds it.

**Network.** Two networks. `data` is `internal` (no route out, nothing published from it) and carries SQL Server, RabbitMQ AMQP, SMTP and OTLP traffic. `public` (fixed /24, `BP_NET_PREFIX`) holds only what must publish a port: web, api and the three management UIs. Every published port is bound to `127.0.0.1`. SQL Server, AMQP, SMTP and OTLP are not published; the optional `docker-compose.host-dev.yml` publishes them for developing on the host.

**Secrets.** Only `deploy/.env` (gitignored); compose uses `${VAR:?message}` so a missing value stops `up` with a clear error. `deploy/.env.example` lists every variable with placeholders and is used by CI to start the stack, which proves it is complete.

**CI.** One workflow, least privilege (`contents: read`, no credentials persisted), actions pinned by major version (Dependabot keeps them current; pin to SHAs if the repository ever accepts third-party pull requests). Jobs: backend (restore, build, `dotnet test`), frontend, secret scan, image builds, and a compose smoke that starts the stack from `.env.example` and waits for every healthcheck. **Vulnerability policy:** a known vulnerability in a NuGet package (direct or transitive) fails the build; `npm audit --omit=dev` fails at high or critical and prints the rest as warnings. Rationale: the .NET side already treats NuGet audit warnings as errors at restore, so the gate adds no new class of failure; npm advisories in low or moderate bands are frequent and often unreachable, so they are reported but do not block. Both run weekly as well, because advisories appear without commits. gitleaks scans the full history.

## Alternatives considered

- Chiseled images: smaller, but no fontconfig/OpenMP and no shell for healthchecks.
- A `--healthcheck` switch in the apps or a copied static binary: more code or another binary to patch; `bash` is already present.
- Running the containers as `Development`: fewer settings, but it would ship DevAuth-capable code paths, verbose health bodies and the seed endpoint as the default.
- One flat network: simpler, but every service would be reachable from the web container and the database would share a segment with a published port.
- Publishing all infrastructure ports as before: kept only as an opt-in override.

## Consequences

- The local stack runs SQL Server as `sa` and lets the Api migrate on start; both are for development. A real deployment needs a least-privilege login, a deploy-time migration (`Database__MigrateOnStartup=false`), TLS in front, `AllowedHosts` and a real SMTP server (the Worker would then also need a route out of the `data` network).
- Report files live on the named volume `report-data`, shared by Api and Worker (single host).
- `mssql` and `aspire-dashboard` still follow floating tags; the compose Dependabot ecosystem proposes bumps for the pinned ones.
