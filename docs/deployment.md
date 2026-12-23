# Running BP Bastion

Decisions behind this layout: [ADR 0029](adr/0029-container-packaging-and-ci.md) (local stack), [ADR 0039](adr/0039-hosting.md) (hosting), [ADR 0041](adr/0041-production-stack.md) (production and demo).

| Stack | File(s) | For |
|---|---|---|
| Local | `docker-compose.yml` | development on your machine; loopback only |
| Demo | `docker-compose.prod.yml` + `docker-compose.demo.yml`, via `demo.ps1` | public demo on demand, synthetic data |
| Production | `docker-compose.prod.yml` | a server with its own domain |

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
- The local stack uses `sa`, migrates on start and has no TLS. Do not expose it; use one of the two stacks below.

## Public demo (Tailscale Funnel)

Synthetic data only. Real readings, yours included, never go into a published stack.

Once, by the owner:

1. Create a Tailscale account (stop if it asks for a card), install the client, give the machine a neutral name (certificate names are public), enable MagicDNS, HTTPS certificates and Funnel.
2. Create `deploy/.env.demo` (gitignored) with new random secrets; nothing is printed and an existing file is kept:

```powershell
./deploy/new-demo-env.ps1 -PublicHost <machine>.<tailnet>.ts.net
```

Add `-WebPort 8081` when port 8080 is taken (the tunnel forwards to that port).

Each time (PowerShell 7):

```powershell
./deploy/demo.ps1 start
```

```powershell
./deploy/demo.ps1 stop
```

`start` closes the tunnel, deletes the old demo volumes, prepares three confirmed accounts with generated data while the stack is private and in Development, switches to Production, checks that the seed endpoint is gone, registration is closed and the demo notice is on, and only then runs `tailscale funnel`. It prints the password once. `-NoPublish` does everything except the tunnel. `stop` closes the tunnel and deletes the stack with its data. Both reset **all** Funnel and Serve settings of the machine.

- Keep the PC awake, and say next to the published link that this is a demo that is often off.
- All visitors share the prepared accounts and can change their data. Recreate the demo to reset it.
- Mail goes to Mailpit (<http://127.0.0.1:8026>), so visitors cannot make the app write to anybody.
- **Check on the first real run:** open the site from a phone on mobile data, then `docker compose -f deploy/docker-compose.prod.yml -f deploy/docker-compose.demo.yml --env-file deploy/.env.demo logs web`. The first column must be the phone's public address. If every line shows a `172.29.41.x` address, set `DEMO_TUNNEL_PEER` to it; if Funnel sends no address, all visitors share one login rate limit.

## Free shared host (single process, ADR 0044)

A demo with synthetic data on a free Windows plan (MonsterASP.NET): no e-mail, no ML detectors, sleeps when idle.

1. Create the account, a .NET 10 website and an MSSQL database (stop if it asks for a card). Choose 64-bit if offered.
2. Run the script once; it creates `deploy/lite.settings.json` (gitignored) with random secrets:

```powershell
./deploy/publish-lite.ps1
```

3. In that file replace the two `PASTE` values (database connection string, site address) and run the script again.
4. Upload the content of `artifacts/lite` with the method the panel offers (WebDeploy or FTP).
5. Open the site and sign in as `demo-stable@example.test`, `demo-spike@example.test` or `demo-trend@example.test` with `Demo:AccountPassword` from the settings file.

## Production

Needs: an x86-64 Linux host with Docker, 4 GB RAM or more, a domain whose A record points at it, only ports 80, 443 and SSH open, and an SMTP account with SPF, DKIM and DMARC set up for the sender domain.

1. Copy `deploy/.env.example` to `deploy/.env` on the server (`chmod 600`), replace every placeholder in both sections. The file never goes into git or a chat.
2. Start:

```powershell
docker compose -f deploy/docker-compose.prod.yml --env-file deploy/.env up -d --build --wait
```

What happens: SQL Server Express starts, `db-init` creates the database and the logins `bp_migrator` (owner of this database) and `bp_app` (read, write, execute; no schema changes), `migrate` applies the migrations and exits, then Api, Worker, web and Caddy start. Caddy gets the certificate and sends HSTS. There is no Mailpit, no seed endpoint and no dashboard; logs are in `docker compose ... logs` (rotated, 5 x 10 MB per service).

- **Update:** stop the applications first, so that nothing runs against a schema that is being changed: `... stop api worker`, then the `up` command above. It runs `db-init` and `migrate` again.
- **Prebuilt images:** build and push elsewhere, set `BP_IMAGE_PREFIX` and `BP_IMAGE_TAG`, run `pull` and then `up -d --wait --no-build`.
- **First administrator:** register (set `REGISTRATION_ENABLED=true` for that moment), confirm the address, run `... exec api dotnet BpBastion.Api.dll admin grant --email ...`, enable two-step verification.
- **Changing a database password:** edit `.env` and run `up` again. `MSSQL_SA_PASSWORD` is the exception: it is set on the first start only.
- **RabbitMQ** has no published management UI; use `... exec rabbitmq rabbitmqctl list_queues`.

### SQL Server Express

| Limit | For this project |
|---|---|
| 10 GB per database | A reading is well under 1 KB with its indexes; five years of one user are about 7,300 readings. Check `sp_spaceused` yearly |
| about 1.4 GB buffer pool, 4 cores | Enough at this size |
| Indexed views are used only with `NOEXPAND` | Every query on `bp.vw_SessionTotals` already has it (ADR 0013) |
| No SQL Server Agent | Not used; jobs run in Quartz |
| No compressed or encrypted backups | Encrypt outside the server (ADR 0039) |

### Memory

Limits: SQL Server 2 GB (engine 1.5 GB), Worker 768 MB, Api 512 MB, RabbitMQ 512 MB, web and Caddy 128 MB. Measured on the production stack shortly after one user's flow, not under load: SQL Server 670 MB, Worker 200 MB, RabbitMQ 160 MB, Api 140 MB, web and Caddy 30 MB together, about **1.2 GB** in all.

### Operations

Deployment with rollback, encrypted backups, restore and alerts: [operations.md](operations.md) (ADR 0042). Still missing: the accounts behind them on a real server, processor agreements and the placeholders of the privacy policy (ADR 0039, item 12; [privacy.md](privacy.md), [incident-response.md](incident-response.md)). **Do not put real people's data on a server before these exist.**
