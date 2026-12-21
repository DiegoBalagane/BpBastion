# BP Bastion – web

React 19 + TypeScript (strict) + Vite, React Router, TanStack Query. Design brief: [DESIGN.md](DESIGN.md).

## Run

```powershell
# terminal 1: Api (Development) on http://127.0.0.1:5103, see the root CLAUDE.md "How to run"
# terminal 2:
cd web
npm ci
npm run dev        # http://localhost:5173, /api is proxied to the Api (override with API_URL)
```

| Script              | Purpose                                                      |
| ------------------- | ------------------------------------------------------------ |
| `npm run build`     | `tsc --noEmit` + production bundle in `dist/`                |
| `npm run lint`      | ESLint (type-aware, jsx-a11y, react-hooks)                   |
| `npm run typecheck` | `tsc --noEmit`                                               |
| `npm run format`    | Prettier (`format:check` for CI)                             |
| `npm run test`        | Vitest + Testing Library + MSW + axe (jsdom), no network      |
| `npm run test:coverage` | same, with a coverage report in `coverage/`                |
| `npm run e2e`         | Playwright scenario against the full compose stack (below)    |
| `npm run api:gen`   | regenerate `src/api/schema.d.ts` from `openapi/openapi.json` |

## Decisions

- **API client: `openapi-typescript` + `openapi-fetch`.** Types come from the Api's OpenAPI document; `openapi-fetch`
  (same author, MIT, ~2 kB) is the typed fetch wrapper over those types, so no hand-written DTOs exist. Orval was
  rejected: it generates hooks and a runtime we would have to review.
- **Generated code is committed** (`openapi/openapi.json` snapshot + `src/api/schema.d.ts`). CI (S12) needs only Node,
  not a running Api. To refresh after a backend change: start the Development Api, then
  `API_URL=http://127.0.0.1:5103 npm run api:gen -- --fetch`, and commit the diff. S12 can add a check that
  regenerating produces no diff.
- **Same origin.** The SPA calls relative `/api/...` URLs. Dev uses the Vite proxy, production serves SPA and Api behind
  one host (S12). The refresh cookie (`Secure; HttpOnly; SameSite=Strict; Path=/api/auth`) therefore needs no CORS.
- **Tokens.** The access token is held in a module variable only (`src/auth/tokenStore.ts`). The refresh token is the
  HttpOnly cookie, invisible to scripts. On load, and ~60 s before expiry, `session.ts` calls `/api/auth/refresh`
  (single flight in a tab, a Web Lock across tabs, because refresh tokens rotate and replay revokes the family).
  A 401 on any other call triggers one refresh and one retry. Logout and failed refresh clear the TanStack cache.
- **Errors.** `ApiError` carries status and the stable ProblemDetails `code` (ADR 0005). `describeError` maps code, then
  status, to Polish text in `src/i18n/pl.ts`; the server's `detail` is never shown. Render errors are caught by
  `ErrorBoundary` (outside the router) and `RouteError` (inside the shell).
- **Linting guardrails.** `dangerouslySetInnerHTML` and `localStorage` are lint errors (storage is allowed only in
  `src/theme/`, for the theme choice).
- **ESLint 9, TypeScript 5.9.** `eslint-plugin-jsx-a11y` does not support ESLint 10 yet, and typescript-eslint /
  openapi-typescript do not support TypeScript 6/7. Revisit when they do.
- **Dependencies (runtime):** react, react-dom, react-router, @tanstack/react-query, openapi-fetch – all MIT.

## Content-Security-Policy

The build has no inline scripts or styles (CSS Modules compile to a file; no `style=` attributes). The Api/host should
send, for the production build:

```
default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self' data:; connect-src 'self';
object-src 'none'; base-uri 'none'; frame-ancestors 'none'; form-action 'self'
```

(The Vite dev server injects inline scripts for HMR; apply the policy to `vite preview`/production only.) S12 wires it.

## S10c: Today and History

- **Chart: Recharts 3.11 (MIT).** One dependency, keyboard tooltip via its accessibility layer (arrow keys on the focused
  chart), themable through CSS variables passed as SVG presentation attributes (no inline style, strict-CSP friendly).
  visx was rejected: it needs several packages and hand-built axes/tooltips for the same result. The chart is loaded with
  `React.lazy` (about 120 kB gzip), so Today and the table view never download it.
- **Data layer:** `src/api/queries.ts` (query options + mutations). Writes are pessimistic (server enforces BR-1…BR-4 and
  a rate limit) and invalidate the `day`, `history`, `stats` and `alerts` key prefixes. History keeps the previous range
  on screen while a new one loads (`keepPreviousData`). Range, view and custom dates live in the URL (`?zakres=&widok=`).
- **Classification of single values** (slot average, critical badge) is computed client-side from `GET /api/settings`
  thresholds (BR-5/BR-7); averages over windows come from the server.
- **Chart data** is a pure transform (`features/history/model.ts`) inside `useMemo`; the chart is `memo`-ed, so tooltip
  hover and unrelated state never rebuild it.

## S10d views

`features/alerts` (list, filter, acknowledge, run analysis, detector matrix), `features/reports` (request form, list with
polling, authenticated PDF download), `features/settings` (form, export, account deletion). Shared: `components/Announcer`
(toasts/live regions), `Dialog`, `Segmented`. Decisions: `docs/adr/0027-alerts-reports-settings-ui.md`.

## Tests (S13d)

**Unit and component tests** (`npm run test`, ~15 s): the real route table and pages are rendered in jsdom, the Api is replaced by MSW handlers (`src/test/`; a request without a handler fails the test). Queries are by role, label and visible text. `src/routes.test.tsx` checks the disclaimer on every route and runs axe on the main views. Colour contrast is not checked in jsdom (no layout engine); it stays in the DESIGN.md token review.

**End-to-end** (`npm run e2e`): one scenario, `e2e/critical-path.spec.ts`: register a throwaway user (credentials generated per run, never stored) -> critical reading -> alert -> ALARM e-mail in Mailpit -> report Completed -> downloaded file is a PDF carrying the disclaimer (text read with pdf.js). The user is deleted afterwards through `DELETE /api/me`. It needs the whole stack:

```powershell
docker compose -f deploy/docker-compose.yml up -d --build --wait   # repo root, deploy/.env from the example
cd web
npm ci
npx playwright install chromium          # or set E2E_CHANNEL=chrome to use the installed Chrome
npm run e2e
```

Environment: `E2E_BASE_URL` (default `http://localhost`), `E2E_MAILPIT_URL` (default `http://127.0.0.1:8025`), `E2E_CHANNEL`. If the stack runs on other ports (separate compose project), set the first two accordingly. Traces and screenshots are written to `test-results/` only for a failed run (both folders are gitignored). CI: unit tests on every PR; e2e on push to main, weekly and on demand (ADR 0031).
