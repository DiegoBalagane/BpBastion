# 0039. Hosting: on-demand demo now, a small EU VPS when a budget exists

- Status: accepted
- Date: 2026-12-22

## Context

Input: [hosting-research.md](../hosting-research.md) (S15a). The owner's constraints:

1. other people must be able to reach the app (public HTTPS address);
2. there is no computer that can run 24/7;
3. the budget is 0 PLN and no payment card.

The stack needs an x86-64 host with about 4 GB RAM and a Worker that always runs.

**No free option meets these requirements.** The only free sets in the research run on the owner's own always-on
computer (excluded by 2). Every free cloud offer lacks RAM, is ARM, sleeps, expires or asks for a card. A second search
for this ADR found no permanent, always-on, 4 GB x86-64 host without a card either. One of the three constraints has to
give way before BP Bastion can be a permanent public service.

Marks: **[unconfirmed]** = not found on a page that was read; **[third party]** = not an official source;
**[summary]** = from a tool's summary of a page, not its verbatim text; **[estimate]** = our calculation.
Web facts were checked on 2026-12-22.

## Decision

### Chosen: public demo on demand, from the owner's everyday computer, 0 PLN

The compose stack runs on the owner's PC and is published with **Tailscale Funnel** only while a demo is being shown.
This is a demo, **not hosting**: it does not meet the availability requirement.

- **Synthetic data only.** No real readings, the owner's included, in a stack that is published. Visitors use prepared
  demo accounts with invented names and `example.test` addresses.
- The stack is seeded in `Development` with the tunnel closed, then switched to `Production`, then published.
  A `Development` stack is never published ([deployment.md](../deployment.md)).
- Reminders, nightly analysis and retention run only while the PC is on. A personal, private use of the app on the same
  PC has the same gaps and needs its own compose project and volumes, never the demo's.

Why Funnel: visitors need no Tailscale account, the `*.ts.net` name is stable, and TLS ends on the owner's machine
("Funnel relay servers do not decrypt the traffic", [docs](https://tailscale.com/kb/1223/funnel)). Personal is
["free forever"](https://tailscale.com/pricing) for non-commercial use. No card according to a
[2023 Tailscale post](https://tailscale.com/blog/pricing-v3); the current sign-up page was not checked **[unconfirmed]**.
If it asks for a card, use the [Cloudflare Quick Tunnel](https://developers.cloudflare.com/cloudflare-one/connections/connect-networks/do-more-with-tunnels/trycloudflare/):
no account at all, but a new address on every start and testing use only.

### Fallback: OVHcloud VPS, about 20-38 PLN/month plus a domain

This is the recommended way to get real, permanent hosting. It needs the owner's explicit yes to a fee; nothing is
ordered by this ADR.

- **VPS-1** (2 vCores, 4 GB, 40 GB NVMe): from 20.07 PLN gross/month. **VPS-2** (4 vCores, 8 GB, 75 GB): from
  37.85 PLN gross/month ([PL page](https://www.ovhcloud.com/pl/vps/), [IE page](https://www.ovhcloud.com/en-ie/vps/)) **[summary]**.
- Take VPS-1 only if the measured production stack stays under about 3 GB (S17); otherwise VPS-2. The research estimate
  of 3.1-3.8 GB suggests VPS-2.
- A weekly backup is included, and an IPv4 address as well **[summary]**. To check on the order page: EU location, KVM,
  minimum term, set-up fee, price after the first period **[unconfirmed]**.
- Same compose stack, SQL Server Express, a TLS proxy (Caddy) in front, images built in CI or on the PC.

### Monthly cost

| | Chosen (demo) | Fallback on VPS-1 | Fallback on VPS-2 |
|---|---|---|---|
| Server | 0 (own PC, some electricity) | 20.07 PLN | 37.85 PLN |
| Domain | 0 (`*.ts.net`) | about 6 PLN (72.56 PLN/year renewal) | about 6 PLN |
| E-mail, backup, monitoring | 0 | 0 (free tiers) | 0 (free tiers) |
| **Total, gross** | **0 PLN** | **about 26 PLN** | **about 44 PLN** |

### E-mail

- **Demo: Mailpit, as today.** No message leaves the machine, so a visitor cannot make the app write to strangers.
  Mailpit stays on loopback; the owner can show it on their own screen.
- **Fallback: Brevo**, SMTP with authentication, 300 messages/day ([limits](https://help.brevo.com/hc/en-us/articles/208580669)),
  [no card](https://www.brevo.com/features/email-api/) **[summary]**. It needs a sender domain with SPF, DKIM and DMARC
  records; a `gmail.com` sender is not planned for. Reserve: Mailjet (200/day, [no card](https://www.mailjet.com/pricing/)).
  Resend is rejected: [account data and logs are stored in the US](https://resend.com/docs/dashboard/domains/regions).
  Alert texts and report PDFs contain health data, so the provider becomes a processor. Brevo's data location and
  agreement must be confirmed first **[unconfirmed]**.

### Domain

- Demo: `<machine>.<tailnet>.ts.net`, free. Certificate names are public (Certificate Transparency logs), so the machine
  gets a neutral name.
- Fallback: a `.pl` domain (about 20.53 PLN the first year, 72.56 PLN renewal **[summary]**), because e-mail needs DNS records.
  DuckDNS would save the fee but gives no usable sender domain.

### Backups

- Demo: none. The data is synthetic and the seed is deterministic.
- Fallback: nightly `BACKUP DATABASE` plus the report volume, encrypted **before** upload with `rclone crypt`, to
  **Backblaze B2**: 10 GB free, ["No credit card required"](https://www.backblaze.com/sign-up/cloud-storage-v2) **[summary]**; an EU region
  must be picked at sign-up **[unconfirmed]**. Keep 30 days, so an erased account disappears from backups within
  30 days. SQL Server Express supports neither compressed nor encrypted backups
  ([editions](https://learn.microsoft.com/en-us/sql/sql-server/editions-and-components-of-sql-server-2022)), hence the outside
  tool. The provider's weekly image is an extra, not the backup. The encryption key and `.env` live in a password
  manager, not beside the backup. A restore is tried before the first real user and then every quarter.

## Alternatives considered

| Option | Why not |
|---|---|
| Own computer 24/7 + tunnel | Meets everything for 0 PLN, but there is no such computer. If one appears (a used mini PC), it replaces the fallback |
| Tailscale Serve (private) | Every visitor would need a Tailscale account; good for the owner's own use only |
| Cloudflare named tunnel | Needs a domain, so not 0 PLN; Cloudflare terminates TLS and sees the traffic |
| AWS Free plan | The closest free cloud: [no payment method "for most new customers"](https://aws.amazon.com/free/free-tier-faqs/), and `m7i-flex.large` has [8 GB](https://aws.amazon.com/ec2/instance-types/m7i/). But the account closes after 6 months or when the $100-200 credit ends. At $0.115/h **[third party](https://www.devzero.io/instances/aws/m7i-flex.large)** plus disk and IPv4, 24/7 use lasts about 1-2 months **[estimate]**. Possible for one time-boxed demo, not as hosting |
| GitHub Codespaces | Free quota without a card, but the [terms](https://docs.github.com/en/site-policy/github-terms/github-terms-for-additional-products-and-features) forbid hosting "any kind of production-facing application", and a session ends after at most 12 hours |
| Azure for Students | $100 a year without a card, active students only; the credit would not cover a 4 GB VM all year **[estimate]** |
| "Free VPS" sites without a card | Unknown operators, renewals every few days; not acceptable even for a login form |
| Oracle, Google, Azure free tiers | Card needed; 1 GB RAM or ARM |
| Free PaaS | No always-on Worker, too little RAM, no shared disk |
| Azure SQL free offer | Card needed; the allowance ends after about 2.3 days (research, section 6) |
| Another database to fit free tiers | Rewrites the T-SQL core and still leaves the Worker without a host |
| mikr.us 3.5 (210 PLN/year) | Cheapest paid, in Poland, but an [LXC container with a shared kernel](https://mikr.us), paid yearly in advance; SQL Server in Docker there is **[unconfirmed]** |
| Hetzner CX23 | EUR 5.99 excl. VAT, but [shown as unavailable](https://www.hetzner.com/cloud/cost-optimized/) |
| netcup VPS 500 | EUR 8.26 excl. VAT on a 12-month term: dearer than OVHcloud for the same 4 GB |
| Contabo Cloud VPS 4 | 8 GB for about EUR 5.76 **[summary]**, cheaper than VPS-2. VAT, term and location were not confirmed; second choice if OVHcloud fails the order-page check |

## Consequences

### Risks

| Risk | Handling |
|---|---|
| The demo is down whenever the PC is off, and people take it for a service | Say so next to every published link |
| A visitor types real health data or a real e-mail address | Demo notice, prepared accounts, volumes deleted after each demo |
| The owner's PC is exposed | Funnel forwards one port (`web`) and only during a demo; other ports stay on loopback; containers are hardened (ADR 0029). A flaw in the app would still be reached on a private machine |
| Behind the tunnel all visitors share one auth rate-limit bucket; one person can lock out the rest | S17, item 1. Tailscale's docs do not say whether Funnel passes the client address |
| Funnel is in beta with an unpublished bandwidth limit | Quick Tunnel as reserve |
| Free offers and prices change | Re-check on the day of ordering |
| Fallback: 4 GB is too little for SQL Server and ML.NET | Measure first; VPS-2 |
| Fallback: one server, no redundancy | Accepted; tested restore |
| Fallback: other people's health data (GDPR art. 9) | The controller is the owner: legal basis and explicit consent, privacy notice, processor agreements, EU location, a check whether an impact assessment is needed. Real users only after this is done; not legal advice |

### Changes for S17 (code and configuration)

Needed for the demo:

1. `web/nginx/default.conf`: take the client address from the tunnel. First log what Funnel really sends and whether a
   visitor can forge it. Trust the header only from the tunnel's own peer address, never from any client. If Funnel sends
   nothing usable, keep the shared bucket and document it.
2. A compose override for a published stack (for example `docker-compose.public.yml`): `MSSQL_PID: Express`,
   `MSSQL_MEMORY_LIMIT_MB`, only `web` published. The Developer edition is licensed for development and test only.
   Use a fresh volume; an edition change on an existing one is untested.
3. `ALLOWED_HOSTS` with the public name; `X-Forwarded-Proto` from the TLS terminator; HSTS on the public name.
4. A visible "demo, do not enter real data" notice, switched on by configuration, and a decision whether open
   registration stays on in a demo. Mail goes to Mailpit, so any flow that needs a mailed code or link (S16) cannot be
   finished by a visitor: the prepared accounts must already be confirmed.
5. A start/stop script: seed with the tunnel closed, switch to `Production`, check, publish; afterwards close the
   tunnel and delete the demo volumes. It must refuse to publish a `Development` stack.
6. `docs/deployment.md`: the demo procedure. Measure the RAM of the whole stack with Express and record it.

Only when the fallback is approved:

7. Caddy as TLS terminator; firewall with only 80/443 and SSH open; Aspire Dashboard and Mailpit out of the public stack.
8. SMTP settings for Brevo through `.env`, and a network with a route out for the Worker (`data` is internal).
9. A least-privilege SQL login instead of `sa`, and migrations as a deploy step (`Database__MigrateOnStartup=false`).
10. Backup and restore scripts with retention and a heartbeat (Healthchecks.io); container health check to the same
    heartbeat, UptimeRobot on `/healthz`.
11. Images built outside the server and pulled by tag; memory limits per container; swap. Keep SQL Server 2022: the 2025
    image is a separate decision.
12. `docs/privacy.md`: processors, backup retention, privacy notice.

### Steps only the owner can do

For the demo:

1. Create a Tailscale account (Personal, with a public-domain login such as Gmail or GitHub), stop if it asks for a
   card, install the client, give the machine a neutral name, enable MagicDNS, HTTPS certificates and Funnel.
2. Generate new values for `deploy/.env` (`MSSQL_SA_PASSWORD`, `RABBITMQ_DEFAULT_PASS`, `JWT_SIGNING_KEY`) and set
   `ALLOWED_HOSTS`. Keep them in a password manager, never in git or in a chat.
3. Keep the PC awake during a demo, and close the tunnel afterwards.

For the fallback, after deciding to pay:

4. Decide on the budget (about 26 or 44 PLN/month) and accept a payment method.
5. Check location, KVM, IPv4, term and renewal price on the OVHcloud order page; order; add an SSH key and turn on 2FA.
6. Buy the domain; set the A record and the SPF, DKIM and DMARC records Brevo gives.
7. Create accounts: Brevo (SMTP key, verified domain), Backblaze B2 (EU region, private bucket, a key limited to it),
   UptimeRobot, Healthchecks.io.
8. Generate the backup encryption key and store it outside the server.
9. Accept the processor agreements (OVHcloud, Brevo, Backblaze) and settle the GDPR points before inviting anyone.

### When to revisit

When any of the three constraints changes: a budget (use the fallback), an always-on x86-64 computer (own computer plus
Funnel, 0 PLN), or private use only (Tailscale Serve).
