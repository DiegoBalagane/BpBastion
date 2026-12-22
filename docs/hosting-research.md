# Hosting research: free ways to run BP Bastion

Research only (session S15a). No decision, no code change. All web facts were **checked on 2026-12-22**. Prices and limits change often: re-check before relying on them.

Marks used:

- **[unconfirmed]** – not found on a page that was read.
- **[third party]** – taken from a non-official site.
- **[summary]** – taken from a search or tool summary of a page, not from its verbatim text.
- **[estimate]** – our own calculation.

## 1. Summary

- **One free set meets all requirements without changing how the app works: your own always-on x86-64 computer + Tailscale Funnel (or a Cloudflare named tunnel, which needs a domain).** It is free apart from electricity and hardware.
- **No free cloud option found meets the requirements permanently.** The blockers are SQL Server (x86-64, at least 2 GB RAM) and a Worker that must run all the time.
- The free Azure SQL database cannot replace the container: the app never lets it pause, so the monthly free allowance is gone in about 2.3 days **[estimate]**.
- Cheapest paid choices: a 4 GB x86-64 VPS from about 17.50 PLN/month (mikr.us, limits apply), or a free ARM VM plus Azure SQL Basic for about EUR 4.47/month (untested).

## 2. What the application needs

Taken from `deploy/docker-compose.yml`, `docs/deployment.md`, the Dockerfiles and the source.

| Need | Detail |
|---|---|
| SQL Server | 2022 Linux container, x86-64 only, at least 2 GB RAM ([Microsoft requirements](https://learn.microsoft.com/en-us/sql/linux/sql-server-linux-setup)). No ARM, no emulation. |
| RabbitMQ | 4.x. The app connects with plain AMQP and reads queue lengths from the management API over HTTP. |
| API | .NET 10, port 8080, readiness check queries SQL Server and RabbitMQ every 15 s. |
| Worker | Always on: Quartz (reminders every minute, nightly ML batch, redelivery), consumers, outbox polling every second. |
| Web | nginx: SPA and same-origin `/api` proxy. |
| Storage | Database volume, broker volume, and a report volume **shared by API and Worker**. |
| E-mail | SMTP with optional StartTLS or implicit TLS. |
| HTTPS | TLS is terminated in front of the stack. The stack publishes ports on loopback only. |

### RAM **[estimate]** (not measured in this session)

| Component | Typical | Notes |
|---|---|---|
| SQL Server | 2048 MB | minimum; cap it with `MSSQL_MEMORY_LIMIT_MB` |
| RabbitMQ | 150–300 MB | |
| API | 200–350 MB | |
| Worker | 250–500 MB | ML.NET and QuestPDF peaks |
| nginx | 20 MB | |
| Aspire Dashboard | 150–300 MB | optional in production |
| Mailpit | 20 MB | replaced by real SMTP |
| OS + Docker | 400–600 MB | |
| **Total** | **about 3.1–3.8 GB** (without Dashboard and Mailpit) | **4 GB is the practical minimum, 6–8 GB is comfortable** |
| Without the SQL container | about 1.0–1.8 GB | if the database is hosted elsewhere |

Images are large (SQL Server about 2.2 GB, API and Worker about 0.6 GB each, RabbitMQ about 0.46 GB), so plan 20 GB of disk or more. Build images off the server (CI or a developer machine) on small hosts.

### Things to fix before any public deployment

These apply to every option below.

1. **SQL Server licence.** The compose file uses `MSSQL_PID=Developer`, which [may not be used in production](https://learn.microsoft.com/en-us/sql/sql-server/editions-and-components-of-sql-server-2022) **[summary]**. Use `Express` (free: 10 GB per database, about 1.4 GB buffer pool, 4 cores **[summary]**). The queries already use `WITH (NOEXPAND)`, so the indexed view also works on Express.
2. **SQL login.** The stack uses `sa` and migrates on start (ADR 0029).
3. **Behind a tunnel, per-IP limits become global.** nginx overwrites `X-Forwarded-For` with the address of its direct peer (`web/nginx/default.conf`). Behind a tunnel or another proxy that peer is the proxy, so all visitors share one auth rate-limit bucket. This needs an nginx change.
4. `ALLOWED_HOSTS` must contain the public host name.
5. `JWT_SIGNING_KEY` must be a new random value, not the example placeholder.

## 3. Own computer + tunnel

| | [Tailscale Funnel](https://tailscale.com/kb/1223/funnel) | [Cloudflare named tunnel](https://developers.cloudflare.com/tunnel/get-started/) | [Cloudflare Quick Tunnel](https://developers.cloudflare.com/cloudflare-one/connections/connect-networks/do-more-with-tunnels/trycloudflare/) |
|---|---|---|---|
| Price | $0 on [Personal](https://tailscale.com/pricing) (6 users, non-commercial) | $0 [Free plan](https://www.cloudflare.com/plans/zero-trust-services/) | $0 |
| Own domain | not possible; only `*.ts.net` | **required** | none, random host name |
| Limits | ports 443, 8443, 10000; unpublished bandwidth limit; beta | tunnel count limit not shown | 200 requests in flight, no uptime guarantee, name changes on every start |
| Card / expiry / sleep | [unconfirmed] | [unconfirmed]; "$0 forever" | no account needed; testing only |
| Fit | yes | yes, with a domain | no (testing only) |

[Tailscale Serve](https://tailscale.com/kb/1242/tailscale-serve) keeps the app inside your private network (no public access). That is the safest choice when only your own devices need it.

Requirements for the computer: x86-64, 8 GB RAM recommended, powered and awake all the time (disable sleep), automatic restart after a power cut. Docker Desktop is free for personal use **[unconfirmed]**. You are the data centre: disk failure and outages are your risk, so off-site backup is mandatory. Data stays at home (an EU location if you live in the EU).

## 4. Free virtual machines

| Option | Free allowance | SQL Server fits? | Card | Expiry / reclaim | EU region | Verdict |
|---|---|---|---|---|---|---|
| [Oracle AMD E2.1.Micro](https://docs.oracle.com/en-us/iaas/Content/FreeTier/freetier_topic-Always_Free_Resources.htm) | 2 VMs, 1/8 OCPU, 1 GB each | no (RAM) | [yes, usually](https://docs.oracle.com/en-us/iaas/Content/FreeTier/freetier.htm) | idle instances may be reclaimed | home region | fails |
| [Oracle Ampere A1](https://docs.oracle.com/en-us/iaas/Content/FreeTier/freetier_topic-Always_Free_Resources.htm) | 2 OCPU, 12 GB, 200 GB disk, 10 TB egress | **no (ARM)** | yes, usually | idle: under 20 % CPU, network and memory for 7 days | home region; EU availability [unconfirmed] | hosts everything except SQL Server |
| [Google Cloud e2-micro](https://docs.cloud.google.com/free/docs/free-cloud-features) | 1 VM (1 GB RAM [unconfirmed]), 30 GB disk, 1 GB egress | no | yes (trial sign-up) | no end date, 30 days notice of change | **US only** | fails |
| [AWS Free plan](https://aws.amazon.com/free/) | $100 + up to $100 credits; types up to [m7i-flex.large](https://docs.aws.amazon.com/AWSEC2/latest/UserGuide/ec2-free-tier-usage.html) | yes on larger types (RAM sizes [unconfirmed]) | not for most new customers | **account closes after 6 months** or when credits run out | yes [unconfirmed per type] | temporary only |
| [Azure free account](https://azure.microsoft.com/en-us/pricing/free-services) | 750 h/month of B1s, B2ats v2, B2pts v2 for 12 months | no (1 GB RAM, [B-series sizes](https://learn.microsoft.com/en-us/azure/virtual-machines/bpsv2-arm) [summary]) | yes | 12 months; $200 credit for 30 days | yes | fails |

Notes:

- Oracle's A1 allowance was cut from 4 OCPU / 24 GB to 2 / 12 on 2026-06-15 ([InfoQ](https://infoq.com/news/2026/07/oracle-cloud-free-tier-limits/) **[third party]**, other posts give a later date). The official page shows 2 / 12. Forum posts also report capacity problems.
- Google charges [$0.005/hour for an external IPv4](https://docs.cloud.google.com/vpc/network-pricing); the free hour per month does not cover a running VM. Whether the e2-micro free tier offsets it is [unconfirmed].
- ARM: the API and Worker Dockerfiles accept `linux-arm64`, but the app has never been run on ARM here; ML.NET on ARM is [unconfirmed].

## 5. PaaS

The app needs an always-on Worker, a disk shared by two services, and about 4 GB RAM. No free tier found offers that.

| Platform | Free allowance | Always-on Worker free? | Disk | Sleeps | Card | EU | Verdict |
|---|---|---|---|---|---|---|---|
| [Render](https://render.com/docs/free) | web service 0.1 CPU / 512 MB, 750 h/month | no | none | after 15 min | [unconfirmed] | [Frankfurt](https://render.com/docs/regions) | fails; free Postgres expires after 30 days |
| [Fly.io](https://docs.fly.io/about/free-plan) | $5 usage/month with card; up to 3 machines, 5 GB volumes. Without card: $1 for 7 days | possible with card, within $5 | per machine; sharing [unconfirmed] | without card machines stop after 5 min | yes for $5 (the [pricing page](https://docs.fly.io/about/pricing) says a card is required for all organisations) | Frankfurt | $5 buys well under 4 GB all month **[estimate]**: fails |
| [Railway](https://docs.railway.com/reference/pricing/plans) | $5 credit/month, 3 services, 0.5 GB each, 0.5 GB volume | runs while credit lasts | 0.5 GB | idle services sleep | no | [Amsterdam](https://docs.railway.com/reference/regions) (free: [unconfirmed]) | fails (RAM) |
| [Koyeb](https://www.koyeb.com/docs/reference/instances) | 1 web service, 512 MB, 0.1 vCPU | **no** | no volumes | after 1 h | [unconfirmed] | Frankfurt | fails |
| [Northflank Sandbox](https://northflank.com/pricing) | 2 services, 2 jobs, 1 database; "always on"; compute limited, sizes [unconfirmed] | yes | included, size [unconfirmed] | no | **yes** | [EU regions](https://northflank.com/docs/v1/application/run/deploy-to-a-region) (Sandbox: [unconfirmed]) | unlikely to fit SQL Server |
| [Zeabur](https://zeabur.com/pricing) | $0 plan manages your own server only | – | – | – | [unconfirmed] | – | no free hosting confirmed |
| [Google Cloud Run](https://cloud.google.com/run/pricing) | monthly vCPU/GiB grant | no: a 24/7 month exceeds it **[estimate]** | ephemeral | scales to zero | [unconfirmed] | yes | fails |
| [Azure Container Apps](https://azure.microsoft.com/en-us/pricing/details/container-apps/) | 180,000 vCPU-s, 360,000 GiB-s | no: exceeds grant **[estimate]** | [unconfirmed] | scales to zero | [unconfirmed] | yes | fails |
| [Back4app](https://www.back4app.com/pricing/container-as-a-service) | 1 web container, 0.25 CPU / 256 MB | [unconfirmed] | [unconfirmed] | [unconfirmed] | no | US on free | fails |

## 6. Azure SQL free offer instead of the container

Source: [free offer](https://learn.microsoft.com/en-us/azure/azure-sql/database/free-offer) and [FAQ](https://learn.microsoft.com/en-us/azure/azure-sql/database/free-offer-faq).

- 100,000 vCore-seconds, 32 GB data and 32 GB backup per month, per database, up to 10 databases per subscription, "for the lifetime of your subscription".
- When the allowance is used up: either the database is unavailable until next month, or you pay.
- Auto-pause after 15 minutes without sessions (fixed for free databases). Minimum 0.5 vCore.
- Point-in-time restore: 7 days, locally redundant.
- Card: an Azure account needs one; the offer pages do not say [unconfirmed]. Regions: chosen once per subscription; EU list [unconfirmed].

### Compatibility with `db/migrations-sql` and the migrations

| Feature | Used by | Azure SQL |
|---|---|---|
| Indexed view, `SCHEMABINDING`, `NOEXPAND` | `001_vw_SessionTotals` and readers | [supported](https://learn.microsoft.com/en-us/sql/relational-databases/views/create-indexed-views) |
| `AFTER UPDATE, DELETE` table trigger | `009_trg_Reading_Revision` | [supported](https://learn.microsoft.com/en-us/sql/t-sql/statements/create-trigger-transact-sql) (server triggers are not, none used) |
| Temporal tables | early migrations turn them on, a later one off | [supported](https://learn.microsoft.com/en-us/sql/relational-databases/tables/temporal-tables) |
| `AT TIME ZONE`, `sys.time_zone_info` | `012_usp_GetMissingSlots` | [supported](https://learn.microsoft.com/en-us/sql/t-sql/queries/at-time-zone-transact-sql), [view](https://learn.microsoft.com/en-us/sql/relational-databases/system-catalog-views/sys-time-zone-info-transact-sql) |
| Custom schemas (`bp`, `auth`, `quartz`), procedures, inline functions, `PERCENTILE_CONT` | many | standard T-SQL; not listed among [differences](https://learn.microsoft.com/en-us/azure/azure-sql/database/transact-sql-tsql-differences-sql-server). Not tested against Azure SQL |
| Cross-database queries, CLR, SQL Agent, `USE` | not used | unsupported |

The schema looks compatible on paper. **It was not tested.**

### Why the free offer still fails

The Worker polls the outbox every second, Quartz checks and fires every minute, and health checks query the database every 15 seconds. [Open sessions prevent auto-pause](https://learn.microsoft.com/en-us/azure/azure-sql/database/serverless-tier-auto-pause-resume). At the 0.5 vCore minimum:

- one month: 0.5 × about 2.6 million seconds = about **1.3 million vCore-seconds**, 13 times the allowance **[estimate]**;
- the allowance ends after about 200,000 seconds = **2.3 days** **[estimate]**.

Stretching the polling intervals does not fix it: a job every minute is far below the 15-minute pause delay. Only a different scheduling design would. Resume also takes up to about a minute and the first connection fails with error 40613, so every data path would need retries (Dapper reads have none today).

**Paid alternative:** Azure SQL Database **Basic** (5 DTU, 2 GB, always on) is EUR 0.1468/day, about **EUR 4.47/month**, in West Europe ([Azure retail price API](https://prices.azure.com/api/retail/prices), queried 2026-12-22, excl. VAT). Performance of this app on 5 DTU is [unconfirmed].

## 7. Free RabbitMQ: CloudAMQP

[Little Lemur plan](https://www.cloudamqp.com/plans.html): free, no card ([docs](https://www.cloudamqp.com/docs/index.html)), shared RabbitMQ, 1 million messages/month, 20 connections, 100 queues, 10,000 queued messages, unused queues removed after 28 days. EU regions such as Frankfurt, Ireland or Warsaw **[summary]**. Removal of idle instances, TLS rules and RabbitMQ version on this plan: [unconfirmed]. ("Loyal Lemming" on the same page is LavinMQ, not RabbitMQ.)

The limits are enough for a home tracker **[estimate]**, but using it needs code work:

- The app has no TLS setting for RabbitMQ. The health check and the dead-letter replay build plain connections, so AMQPS (port 5671) needs a change. Plain 5672 over the internet would expose credentials and message ids.
- The queue-length gauge calls `http://host:15672`, which will not work against a hosted broker.
- The delayed-message plugin is not needed (the app redelivers through Quartz).
- An idle `_error` queue could be removed by the 28-day rule, losing dead letters.

Running RabbitMQ in the same compose stack (150–300 MB) is simpler.

## 8. Free e-mail sending

| Provider | Free limit | Own domain | SMTP | Card | Notes |
|---|---|---|---|---|---|
| [Gmail with app password](https://support.google.com/accounts/answer/185833) | about [500/day](https://support.google.com/mail/answer/22839) | **no** | yes (ports 465/587 [unconfirmed on pages read]) | no | needs 2-step verification; password revoked when the account password changes; best for a personal set-up |
| [Brevo](https://www.brevo.com/free-smtp-server/) | 300/day **[summary]** | recommended; whether mandatory [unconfirmed] | [587, 2525, 465](https://developers.brevo.com/docs/smtp-integration), attachments | [unconfirmed] | EU data location [unconfirmed] |
| [Resend](https://resend.com/pricing) | 3,000/month, 100/day | [**required**](https://resend.com/docs/dashboard/domains/introduction) | [465, 587 and others](https://resend.com/docs/send-with-smtp) | [unconfirmed] | |
| [Mailjet](https://www.mailjet.com/pricing/) | 6,000/month, 200/day | [unconfirmed] | [465, 587 and others](https://dev.mailjet.com/smtp-relay/configuration/) | no | |
| [SMTP2GO](https://www.smtp2go.com/pricing/) | 1,000/month | sign-up rejects public-domain addresses | yes | no | |
| [MailerSend](https://www.mailersend.com/pricing) | 500/month | [unconfirmed], 1 domain | yes | **yes** | |
| [Postmark](https://postmarkapp.com/pricing) | 100/month | [unconfirmed] | yes | no | |
| [Amazon SES](https://aws.amazon.com/ses/pricing/) | credits only, then $0.10 per 1,000 | [unconfirmed] | yes | [unconfirmed] | |

SPF / DKIM / DMARC: for your own domain, publish the records the provider gives you; Google asks all senders for [SPF or DKIM](https://support.google.com/a/answer/81126). PDF attachments must be checked with the chosen provider (confirmed only for Brevo).

## 9. Domain

| Option | Price | Notes |
|---|---|---|
| `*.ts.net` (Tailscale) | free | only with Tailscale |
| [DuckDNS](https://www.duckdns.org/faqs.jsp) subdomain | free | limits and expiry [unconfirmed]; works with a public IP and Let's Encrypt; no SPF/DKIM control to rely on for e-mail [unconfirmed] |
| [deSEC dedyn.io](https://desec.readthedocs.io/en/latest/dyndns/configure.html) | free | limits [unconfirmed] |
| [eu.org](https://nic.eu.org) | free | approval-based; use with a Cloudflare tunnel [unconfirmed] |
| [`.pl` at OVHcloud](https://www.ovhcloud.com/pl/domains/tld/pl/) | about 20.53 PLN first year, 72.56 PLN renewal (gross) **[summary]** | |
| `.com` / `.xyz` at Cloudflare | about $11.17 / $13.50 per year **[third party](https://cfdomainpricing.com/)** | |
| [GitHub Student Pack](https://education.github.com/pack) | free first year | students only; renewal is paid |

## 10. Off-server backups

Back up the SQL database (`BACKUP DATABASE`), the report volume and the `.env` secrets (separately). Backups contain health data: **encrypt them before upload** (for example with [rclone](https://rclone.org) `crypt`) and apply a retention period, because account deletion does not reach old backups.

| Service | Free | Card | Notes |
|---|---|---|---|
| [Cloudflare R2](https://developers.cloudflare.com/r2/pricing/) | 10 GB, free egress | [unconfirmed] | EU jurisdiction option [unconfirmed] |
| [Backblaze B2](https://www.backblaze.com/cloud-storage/pricing) | 10 GB | [unconfirmed] | EU region [unconfirmed] |
| [Oracle object storage](https://docs.oracle.com/en-us/iaas/Content/FreeTier/freetier_topic-Always_Free_Resources.htm) | amount [unconfirmed] | yes | |

A restore must be tried at least once.

## 11. Availability monitoring

| Service | Free | Card | Use |
|---|---|---|---|
| [UptimeRobot](https://uptimerobot.com/pricing/) | 50 monitors, 5-minute interval | no | external HTTPS check |
| [Better Stack](https://betterstack.com/pricing) | 10 monitors, "for personal use" | [unconfirmed] | external check |
| [Healthchecks.io](https://healthchecks.io/pricing/) | 20 jobs | [unconfirmed] | heartbeat from a cron job: Worker alive, backup ran |

`/health` is deliberately not exposed through nginx, so an external monitor sees only the web container (`/healthz`). Watch API, Worker and database with a local script that reads container health and pings a heartbeat. With Tailscale Serve only (no public address) use heartbeats.

## 12. Which sets meet the requirements

"Meets" = runs all components all the time, with HTTPS, e-mail and persistent storage, with no expiry.

| Set | Cost | Meets? | Why / catch |
|---|---|---|---|
| **A.** Own x86-64 PC + Tailscale Funnel + Gmail or Brevo + R2/B2 + UptimeRobot | $0 + electricity | **yes** | home uptime; `ts.net` name; nginx rate-limit fix |
| **B.** Own PC + Cloudflare named tunnel | domain price | **yes** | free only with a free domain that Cloudflare accepts [unconfirmed] |
| **C.** Own PC + Tailscale Serve (private) | $0 | **yes**, private use | not reachable from the public internet |
| Oracle A1 + Azure SQL free | $0 | **no** | database allowance gone in about 2.3 days |
| Any free VM with the SQL container | $0 | **no** | 1 GB RAM, or ARM |
| Any free PaaS | $0 | **no** | no Worker, too little RAM, sleeping or expiry |
| AWS Free plan / Azure or Google trial credit | $0 for 1–6 months | only temporarily | expires |

**So: there is no free cloud hosting that meets the requirements. The only free sets run on your own hardware.**

### Cheapest paid variants

| Variant | Price | Card / term | Caveats |
|---|---|---|---|
| [mikr.us 3.5](https://mikr.us), 4 GB, EU (Finland or Poland) | 197 or 210 PLN/**year** gross (about 16.40–17.50 PLN/month) | yearly only; card [unconfirmed] | shared IPv4 with forwarded ports (use a tunnel); throttled CPU; virtualisation type and whether SQL Server runs there [unconfirmed] |
| [OVHcloud VPS-1](https://www.ovhcloud.com/pl/vps/), 4 GB | about 20.07 PLN/month gross **[summary]** | [unconfirmed] | EU datacentre choice, IPv4 and term [unconfirmed] |
| [Hetzner CX23](https://www.hetzner.com/cloud), 4 GB | about EUR 5.49 + 0.50 IPv4/month excl. VAT **[third party](https://costgoat.com/pricing/hetzner)** | [unconfirmed] | the official page showed CX as not available; [CPX22](https://www.hetzner.com/cloud/regular-performance/) is EUR 16.99–19.99 excl. VAT |
| [netcup VPS 500](https://www.netcup.com/en/server/vps), 4 GB | EUR 8.26/month excl. VAT (9.50 with 19 %) | 12 months | x86, EU |
| Oracle A1 (free) + Azure SQL Basic | about EUR 4.47/month excl. VAT | both need a card | two providers, latency between them, 2 GB database limit, ARM and Azure SQL both untested, idle reclaim risk |

4 GB leaves little headroom: cap SQL Server at about 2 GB, drop Mailpit and the Dashboard, and add swap. A free DuckDNS name plus a TLS proxy (for example Caddy) covers HTTPS on a VPS with a public IPv4.

## 13. Health data note

This application stores health data. Hosting other people's data on any third-party service brings GDPR duties (processor agreement, EU location, deletion from backups). For strictly personal or household use, set A or C keeps the data with you.

## 14. Open items to verify before choosing

- Whether SQL Server 2022 runs on the chosen VPS (virtualisation type), and measured RAM use of the whole stack with Express.
- Current Hetzner, OVHcloud and domain prices on the order page.
- Brevo sender rules and EU data location.
- If a split set is considered: a trial deployment against Azure SQL and on ARM.
