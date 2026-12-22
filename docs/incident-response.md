# Personal data breach: what to do

Blood-pressure readings are health data (GDPR art. 9). This is an operating procedure, **not legal advice**; it has not
been checked by a lawyer. Text in square brackets must be filled in before real people use the application.

## Roles and contacts

| Who | Value |
|---|---|
| Controller, decides and reports | [TO FILL IN: name, address] |
| Contact address for users | [TO FILL IN: e-mail] |
| Data protection officer | [TO FILL IN: appointed? contact] |
| Deputy when the controller is unreachable | [TO FILL IN] |
| Lawyer | [TO FILL IN] |
| Processor contacts (server, e-mail, backup, tunnel) | [TO FILL IN: OVHcloud, Brevo, Backblaze, Tailscale: how to report an incident] |

A breach is any security incident that leads to destruction, loss, change, unauthorised disclosure of or access to
personal data. Examples here: a leaked `.env`, database password or JWT key; a copied database, report volume or backup;
one user seeing another's data; a report or alert e-mailed to the wrong person; data lost with no usable backup.

## Clock

**72 hours** to notify the supervisory authority, counted from the moment you know with reasonable certainty that
personal data is affected (art. 33). If the facts are incomplete, notify with what you have and add the rest later;
a late notification must give the reason for the delay.

## Steps

### 1. Contain (first hour)

1. Start the incident log (below) with the time you learned of it, in UTC.
2. Cut the exposure. Demo: `./deploy/demo.ps1 stop` closes the tunnel **and deletes the demo volumes**, so copy the logs
   first. Production: `docker compose -f deploy/docker-compose.prod.yml --env-file deploy/.env stop caddy`.
3. Save evidence before changing anything: `docker compose ... logs --no-color > incident-logs.txt` (logs rotate),
   and a copy of the database if it can be taken safely. Keep the copies private: they are personal data.

### 2. Close the hole

| What leaked | Action |
|---|---|
| JWT signing key | New `JWT_SIGNING_KEY` in `.env`, run `up` again: every access token dies |
| Sessions or one account | `UPDATE auth.RefreshToken SET RevokedAtUtc = SYSUTCDATETIME() WHERE RevokedAtUtc IS NULL;` (add `AND UserId = ...` for one account), plus the key change above; tell the user to reset the password |
| Database password | New `DB_APP_PASSWORD` / `DB_MIGRATOR_PASSWORD`, run `up` again; `sa` must be changed inside SQL Server (`ALTER LOGIN sa`) |
| RabbitMQ, SMTP, backup keys, tunnel account | New secret at the provider or in `.env`; revoke the old one |
| Administrator account | `dotnet BpBastion.Api.dll admin revoke --email ...` and `admin reset-mfa` |
| A software flaw | Fix, test, redeploy before reopening |

### 3. Assess the risk (same day)

Write down: what data (categories), how many people and records, who got it, whether it was encrypted, whether it can be
recalled, and what can happen to the people (discrimination, embarrassment, fraud, a health decision based on changed
or missing readings).

- **Unlikely to result in a risk** (for example an encrypted backup whose key is safe): no notification; record the
  reasoning in the register.
- **A risk**: notify the authority within 72 hours.
- **A high risk**: also tell the affected people without undue delay (art. 34). Health data read by a stranger should be
  assumed high risk unless you can show otherwise.

### 4. Notify

| Who | When | How |
|---|---|---|
| Prezes Urzędu Ochrony Danych Osobowych (the authority for a controller established in Poland) | Risk: within 72 h | The breach notification form and electronic filing options listed on uodo.gov.pl [CHECK the current route before real users] |
| Affected users | High risk: without undue delay | E-mail to each, one recipient per message; a notice in the app as well if e-mail may be compromised |
| Processors | At once, when the incident is on their side or their help is needed | Their incident contact |
| CERT Polska | Optional, for an attack | incydent.cert.pl |
| Police | When a crime is suspected | Local unit |

If you are a processor for somebody else (not the case today), tell that controller without undue delay instead.

### 5. After

Restore service, verify the fix, add a test, update this document and [privacy.md](privacy.md), and close the register
entry with what changed.

## Incident log and register

Art. 33(5): record **every** breach, notified or not. Keep the register outside the server and out of git (it contains
personal data).

| Field | Content |
|---|---|
| Number, date and time of discovery (UTC), who found it | |
| When it happened, how long it lasted | |
| What happened and the cause | |
| Data categories, approximate number of people and records | |
| Likely consequences and risk level, with reasoning | |
| Actions taken, with times | |
| Notified: authority (date, reference), people (date), others; or why not | |

## Templates

In Polish, because that is what is sent. Fill every bracket; send nothing with a bracket left in it.

### Notification to the authority (content required by art. 33(3))

> **Zgłoszenie naruszenia ochrony danych osobowych** (wstępne / uzupełniające / kompletne)
>
> Administrator: [nazwa, adres]. Kontakt: [imię i nazwisko, e-mail, telefon].
> Inspektor ochrony danych: [dane lub „nie wyznaczono”].
>
> 1. Czas naruszenia: [od–do]. Czas stwierdzenia: [data, godzina]. [Jeśli po 72 godzinach: przyczyna opóźnienia.]
> 2. Charakter naruszenia: [co się stało: poufność / integralność / dostępność; przyczyna].
> 3. Kategorie i przybliżona liczba osób: [użytkownicy aplikacji BP Bastion, liczba].
> 4. Kategorie i przybliżona liczba wpisów: [adresy e-mail, nazwy; dane o zdrowiu: ciśnienie, tętno, notatki, alerty, raporty; liczba].
> 5. Możliwe konsekwencje: [opis].
> 6. Środki zastosowane i proponowane: [zabezpieczenie, zmiana kluczy, poprawka, informacja dla osób].
> 7. Czy osoby zostały zawiadomione: [tak, data / planowane do / nie, dlaczego].

### Message to affected users (art. 34)

> Temat: Ważne: naruszenie ochrony Twoich danych w BP Bastion
>
> Dzień dobry,
>
> [data] stwierdziliśmy naruszenie ochrony danych, które dotyczy Twojego konta.
>
> **Co się stało:** [prostym językiem].
> **Jakie dane:** [lista].
> **Co to może oznaczać dla Ciebie:** [możliwe skutki].
> **Co zrobiliśmy:** [działania].
> **Co możesz zrobić:** zmień hasło (także tam, gdzie używasz takiego samego), włącz weryfikację dwuetapową, uważaj na
> wiadomości proszące o dane lub hasło. [Inne zalecenia.]
>
> Pytania: [e-mail kontaktowy]. Masz prawo złożyć skargę do Prezesa Urzędu Ochrony Danych Osobowych (uodo.gov.pl).
>
> [Podpis administratora]

## Before real users

Fill in the placeholders, check the authority's current filing route, settle processor agreements and their incident
contacts, and rehearse steps 1 and 2 once.
