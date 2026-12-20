# Security policy

BP Bastion handles health data (blood pressure), so security reports are welcome and taken seriously.

## Reporting a vulnerability

Please **do not open a public issue**. Use GitHub's private vulnerability reporting on this repository (Security tab, "Report a vulnerability"). Include what you found, how to reproduce it and what it affects. You will get an acknowledgement within a few days; fixes are handled on a best-effort basis, as this is a personal project without an SLA.

## Scope

In scope: the Api, Worker and web code in this repository, the container and compose configuration, and the CI workflow. Out of scope: third-party services you connect it to, and findings that need a modified, non-default configuration (for example a `Development` stack exposed to the internet, which is documented as unsupported).

## Supported versions

Only the latest commit on `main`.

## What the project already does

Secrets only through environment variables (never in git; the CI scans the full history with gitleaks), short-lived JWT access tokens with rotating, reuse-detecting refresh tokens, per-user query scoping, parameterised SQL, strict input binding, rate limiting, a strict CSP, non-root read-only containers, an internal-only backend network, and logs that contain identifiers but never measurement values or personal data. Details: [docs/adr](docs/adr), [docs/privacy.md](docs/privacy.md), [docs/observability.md](docs/observability.md).

## Please do not

Put real health data into issues, pull requests or reports. Use the synthetic data generator (`docs/seeding.md`).
