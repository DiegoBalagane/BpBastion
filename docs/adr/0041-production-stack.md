# 0041. Production and demo stacks

- Status: accepted
- Date: 2026-12-22
- Implements ADR 0039 (demo items 1-6, fallback items 7-9 and 11).

## Context

ADR 0029 built a local stack: `sa`, migrations on start, SQL Server Developer, Mailpit, a dashboard, no TLS. ADR 0039
chose a demo behind Tailscale Funnel and, later, a small VPS.

## Decision

- **A standalone `docker-compose.prod.yml`**, not an override: an override cannot reliably remove services and published
  ports. The demo is an override on top of it, so it runs what production runs (Express, the two logins, hardening).
- **TLS and HSTS at the edge.** Caddy 2 (Apache-2.0, approved by the owner) in production, Tailscale in the demo, where
  nginx adds the HSTS header. The Api keeps `Hosting:RedirectToHttps=false`; its own redirect stays for a host without a proxy.
- **Client address.** nginx takes `X-Forwarded-For` and `X-Forwarded-Proto` only from one configured peer
  (`TRUSTED_PROXY`): Caddy's fixed address, or the edge network's gateway in the demo. The Api still trusts the web
  container only. Tailscale's source sets (does not append) `X-Forwarded-For` for proxied requests; this was read in
  part from a summary and not tested on a live tunnel. In the demo every process on the host is that peer, which is
  acceptable on loopback.
- **Hosts.** `AllowedHosts` is `PUBLIC_HOST` plus `localhost` (the container health check).
- **Database.** A one-shot `db-init` (the only client of `sa`) creates the database and two logins; `migrate`
  (`BpBastion.Api.dll migrate`) runs as `bp_migrator` (`db_owner`); Api and Worker run as `bp_app`
  (`db_datareader`, `db_datawriter`, `EXECUTE`). `READ_COMMITTED_SNAPSHOT` is set explicitly, because EF Core did it
  only when it created the database itself. Express needed no schema change (`NOEXPAND` was already there).
- **SMTP** is configuration only; the Worker has its own network for the way out. The other application networks are internal.
- **Demo notice** comes from `Hosting:DemoNotice` through `GET /api/auth/config`. Registration is off in the demo;
  `demo.ps1` prepares confirmed accounts before the tunnel opens and refuses to publish a Development stack.
- **Pinned images**: SQL Server `2022-CU28-GDR1` (the engine version the floating tag had, so dev volumes are not
  downgraded), Aspire Dashboard 13.6.5, Caddy 2.11.9, nginx 1.31.7, Node 24.15.0, BusyBox 1.38.0. Tags, not digests;
  Dependabot proposes bumps (compose and Dockerfiles).

## Alternatives considered

- TLS in nginx with mounted certificates: no new image, but issuing and renewal by hand.
- Schema-scoped grants instead of the `db_datareader`/`db_datawriter` roles: more precise, but every new schema would
  need a grant, and the application owns every table of this database anyway.
- Docker secrets instead of `.env`: on a single host without Swarm they are files on the same disk.
- An external migration bundle: a second artefact to build; the Api image already holds the migrations.

## Consequences

- `bp_app` can still read and change all rows, including the audit table: the limit protects the schema and the server.
- Secrets are environment variables, visible to anyone who can use Docker on the host.
- An update must stop Api and Worker first; there is no zero-downtime deployment.
- Not done: backups, monitoring, privacy notice and processor agreements (ADR 0039, items 10 and 12).
