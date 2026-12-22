# Running BP Bastion

Decisions behind this layout: [ADR 0029](adr/0029-container-packaging-and-ci.md).

## One command

```powershell
Copy-Item deploy/.env.example deploy/.env      # then replace every placeholder (see the comments in the file)
docker compose -f deploy/docker-compose.yml up -d --build
docker compose -f deploy/docker-compose.yml ps    # every service: healthy
```

The first start builds three images and applies the database migrations (the Api does it, the Worker waits for the Api). Open <http://localhost> (set `WEB_PORT` if port 80 is taken).

| Service | Purpose | Reachable at (loopback only) |
|---|---|---|
| `web` | SPA + reverse proxy for `/api` | `http://localhost:${WEB_PORT:-80}` |
| `api` | REST API | `http://127.0.0.1:${API_PORT:-5103}` (also via `web`) |
| `worker` | consumers, Quartz jobs, report saga, ML.NET | none (health inside the container) |
| `mssql` | SQL Server 2022 Developer | none (`data` network only) |
| `rabbitmq` | broker, management UI | `http://127.0.0.1:${RABBITMQ_MGMT_PORT:-15672}` |
| `mailpit` | catches every e-mail the Worker sends | `http://127.0.0.1:${MAILPIT_UI_PORT:-8025}` |
| `aspire-dashboard` | traces, metrics, logs | `http://127.0.0.1:${ASPIRE_UI_PORT:-18888}` |

## Accounts (ADR 0040)

- Open registration is **off**. Set `REGISTRATION_ENABLED=true` in `deploy/.env` to let people create accounts; new accounts must confirm their address (the mail lands in Mailpit locally). Set `PUBLIC_BASE_URL` to the address people use, it is the base of the links.
- Operator commands, run on the server:

```powershell
docker compose -f deploy/docker-compose.yml exec api dotnet BpBastion.Api.dll admin grant --email someone@example.com
```

`revoke` takes the role away, `reset-mfa` turns two-step verification off for somebody who lost both the authenticator and the recovery codes. An administrator has the role only in a session that passed two-step verification.

## Demo data

Production mode has no seed endpoint. For a demo on your own machine set `BP_ENVIRONMENT=Development` in `deploy/.env`, recreate the stack (`up -d`), register in the UI, then, with the bearer token of your account:

```
POST /api/dev/seed?scenario=rising-trend      (see docs/seeding.md and api.http)
```

Switch back to `Production` afterwards. A Development stack must never be reachable from outside the machine.

## Developing on the host

Run Api, Worker or `npm run dev` on the host against containerised infrastructure:

```powershell
docker compose -f deploy/docker-compose.yml -f deploy/docker-compose.host-dev.yml up -d mssql rabbitmq mailpit aspire-dashboard
```

The override publishes SQL Server (1433), AMQP (5672), SMTP (1025) and OTLP (4317) on loopback. The host-run processes read the variables listed at the end of `deploy/.env.example`.

## Operations

- Stop, keep data: `docker compose -f deploy/docker-compose.yml down`. Stop and **delete all data** (database, broker, report PDFs): add `-v`.
- Logs: `docker compose -f deploy/docker-compose.yml logs -f api worker`.
- Rotating `JWT_SIGNING_KEY` signs every user out. Changing `MSSQL_SA_PASSWORD` after the first start does not change the password inside an existing `mssql-data` volume.
- Real SMTP: set `Notifications__Smtp__*` on the `worker` service in an override file and give it a network with a route out. Credentials require `StartTls` or `SslOnConnect`.
- Not covered: TLS, backups, a least-privilege database login, deploy-time migrations. See ADR 0029, "Consequences".
