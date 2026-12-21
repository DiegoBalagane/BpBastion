# 0031 – Frontend test strategy (S13d)

## Status
Accepted (2026-12-21)

## Context
S13d adds tests to `web/` only. The behaviour that matters is user-visible: validation messages, status text, polling, auth redirects, the disclaimer. The acceptance scenario of stage 10 crosses Api, Worker, RabbitMQ and SMTP.

## Decision
- **Component tests** with Vitest 5 + Testing Library + user-event + MSW 3 (all MIT), jsdom. The tests render the real `routes` (exported from `routes.tsx` for this) through `createMemoryRouter`, so guards, lazy pages and the layout are exercised, not mocked. Selectors are role/label/text only; no snapshots, no component internals.
- **MSW starts at module load of the setup file** (not in `beforeAll`) because openapi-fetch captures `globalThis.fetch` once; and `Request` is wrapped to resolve `/api/...` against the jsdom origin. MSW 3 passes unhandled requests through, so the setup records them and fails the test in `afterEach`.
- **axe** through jest-axe (MIT) on the five app views, login and register, and Today with the form open, errors and the critical banner. Contrast is out of scope in jsdom.
- **E2E**: one Playwright scenario (Apache-2.0) against the compose stack, never a dev server. Waits are web-first assertions and `expect.poll` on Mailpit; no fixed sleeps. The PDF is checked for header, trailer, page count and its text, extracted with pdfjs-dist (Apache-2.0, e2e only; owner approved) because QuestPDF compresses content streams and subsets fonts.
- **CI**: unit tests with coverage in the existing frontend job (every PR). The e2e job builds three images and starts seven containers (~10 min), so it runs on push to main, on the weekly schedule and by `workflow_dispatch`, not on pull requests. Failure uploads the Playwright report (trace and screenshot exist only on failure).

## Alternatives
- Mocking the router and pages per test: faster to write, but misses guards, lazy loading and layout (the disclaimer and the focus handling live there).
- `msw` in `beforeAll` with a fetch wrapper: captured the unpatched fetch and produced real network calls; rejected.
- E2E on every PR: robust but slow and flaky-prone for a home project; the on-demand trigger covers risky PRs.
- Reading the PDF by regex on raw bytes: cannot see compressed text, so it would not prove the disclaimer.

## Consequences
- Three defects found by the tests were fixed in separate commits (return path after login, ARIA on the notification region, disclaimer on the router error page; see the progress log).
- `tsconfig.json` now includes `e2e/` and `playwright.config.ts` so ESLint is type-aware there; `npm run build` therefore type-checks them as well.
- Coverage is reported, not gated.
