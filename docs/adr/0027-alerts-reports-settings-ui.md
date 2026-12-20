# 0027. Alerts, Reports and Settings views

- Status: accepted
- Date: 2026-12-20

## Context

S10d adds three views on the S10b foundation: a report list needs data the Api did not expose, polling must stop by
itself, an account-deletion confirmation needs a focus trap, and the time-zone field must be searchable. The design brief
forbids a UI kit and new libraries without a reason.

## Decision

- **`GET /api/reports`** returns the caller's 20 most recent reports (one query on the saga table, newest first, same
  `ReportResponse` shape). Without it the UI could only list ids kept client-side (`localStorage` is banned, ids would be
  lost on another device). No schema change; no new per-user data, so privacy registry and export are unchanged.
- **Polling** is one TanStack Query `refetchInterval` on the list, not one request per report: 2 s, 5 s, 10 s, 15 s by
  the age of the oldest active report, `false` once every report is `completed`/`failed` or after 15 minutes (the saga
  times out at 10). Hidden tabs pause polling (library default). A report that becomes terminal while the page is open is
  announced.
- **Modal** is the native `<dialog>` + `showModal()` (inert background, focus trap, Esc, focus returns to the opener),
  no backdrop-click close because it confirms a destructive action. The password field lives inside the dialog subtree, so
  it is discarded on close.
- **Announcements**: two always-mounted live regions (`role="status"` for success/info, `role="alert"` for errors) that
  are also the visible toasts. Errors never time out (WCAG 2.2.1).
- **Time zone** is a text input with `<datalist>` from `Intl.supportedValuesOf('timeZone')`, re-validated on submit
  against that list (and the stored value); the server validates again.
- **Downloads** (PDF, export) are authenticated `fetch` to a Blob and an object-URL anchor, so the token is never in a
  URL. The API client keeps a pristine clone of each request body so the silent 401 refresh can replay PUT/POST/DELETE
  requests (the earlier retry threw "body already used" and surfaced as a network error).
- Settings thresholds mirror the Domain safe bounds client-side for fast feedback; the server stays authoritative.

## Alternatives considered

- Keeping report ids in `sessionStorage`/`localStorage`: lost per device, and storage of identifiers is banned by lint.
- One `GET /api/reports/{id}` poll per active report: N requests per tick.
- A dialog or combobox library (Radix, Headless UI): extra dependency for two primitives the platform provides.
- Fixed 3 s polling: wastes requests on the long tail and never stops.

## Consequences

- A user with more than 20 reports sees only the newest 20 (no paging yet).
- `Intl.supportedValuesOf` lacks some legacy aliases; the stored zone is always accepted.
- The deletion and settings-with-password requests share the per-IP auth rate limit, so repeated wrong passwords answer 429.
