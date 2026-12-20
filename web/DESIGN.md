# BP Bastion web – design brief

Status: S10b foundation. Views (Today, History, Alerts, Reports) build on these tokens and rules.

## Audience and tone

- A person who checks blood pressure once or twice a day, often older, sometimes anxious about the numbers.
- The UI must feel like a calm, well-kept paper logbook: quiet surfaces, large readable type, one clear action per screen.
- Never alarming: no flashing, no red-by-default, no exclamation marks, no countdowns. Abnormal values are
  described in plain Polish ("Podwyższone", "Wymaga uwagi") with the mandatory disclaimer always visible.
- Copy is Polish, short, in second person ("Zapisz pomiar"). All strings live in `src/i18n/pl.ts`.

## Technology decisions

- **Styling: CSS Modules + CSS custom properties (tokens).** No runtime, no build plugin beyond Vite, works with a strict
  CSP (`style-src 'self'`, no inline styles), and tokens are the single source of truth for light/dark. Tailwind was
  rejected: it adds a build dependency and utility-class noise for ~10 screens, and the token layer is needed anyway.
- **No UI kit.** The surface is small (shell, forms, a few cards). Radix/MUI would add dependency weight and a visual
  language we would have to fight. Accessible primitives are written by hand against the checklist below.
- **System font stack** (no web fonts: faster, no third-party requests, CSP-friendly, familiar to older users).

## Type scale

Base is **18 px** (`1.125rem`) for comfortable reading; line height 1.55 for body, 1.25 for headings. Ratio ~1.25.

| Token         | Size     | Use                           |
| ------------- | -------- | ----------------------------- |
| `--text-sm`   | 0.875rem | Footnotes, helper text (min.) |
| `--text-base` | 1rem     | Body (= 18 px root)           |
| `--text-lg`   | 1.25rem  | Lead text, card titles        |
| `--text-xl`   | 1.5rem   | Section headings (h2)         |
| `--text-2xl`  | 2rem     | Page title (h1)               |
| `--text-num`  | 2.75rem  | Reading values (tabular nums) |

Numbers use `font-variant-numeric: tabular-nums`. Weights: 400 body, 600 headings/labels. Never below 14 px effective.

## Spacing, shape, elevation

- 4 px grid: `--space-1…8` = 0.25, 0.5, 0.75, 1, 1.5, 2, 3, 4 rem-ish steps (see `tokens.css`).
- Radius: `--radius-sm` 6 px (controls), `--radius-md` 10 px (cards). Nothing fully round except status dots.
- No shadows; hierarchy via surface/border contrast. Cards are 1 px bordered, not floating.
- Touch targets ≥ 44 × 44 px. Content max width 72 rem; forms 28 rem.
- Layout: single column from 375 px; at ≥ 48 rem the nav moves from a bottom-anchored wrapping bar to a top bar.

## Color tokens

Warm paper neutrals plus a deep teal accent (not purple/indigo). Contrast ratios were computed (WCAG 2.x).

| Token              | Light     | Dark      | Notes                                                |
| ------------------ | --------- | --------- | ---------------------------------------------------- |
| `--bg`             | `#f6f4ef` | `#111819` | page                                                 |
| `--surface`        | `#ffffff` | `#192123` | cards, inputs                                        |
| `--text`           | `#1c2427` | `#e9eff0` | 14.4:1 / 15.5:1 on bg                                |
| `--text-muted`     | `#4b595e` | `#a8b6b9` | ≥ 6.6:1 on bg and surface                            |
| `--border`         | `#cfd6d6` | `#33403f` | decorative dividers only                             |
| `--control-border` | `#6f7e83` | `#6d7d81` | inputs/buttons, ≥ 3:1 (WCAG 1.4.11)                  |
| `--accent`         | `#0b5d66` | `#6bcad2` | links, primary button; 6.9:1 / 9.4:1 on bg           |
| `--on-accent`      | `#ffffff` | `#06262b` | text on accent, 7.6:1 / 8.3:1                        |
| `--danger`         | `#a3261a` | `#f5a08a` | form errors (always with icon + text), 7.4:1 / 8.0:1 |

### Status colors (colorblind-safe, never color-only)

Hues are separated by lightness and by hue family that survives deuteranopia/protanopia (blue → amber → vermilion →
magenta-dark), and each status carries a **distinct shape glyph and a text label**:

| Status   | Glyph | Label (pl)   | Light fg/bg         | Dark fg/bg          |
| -------- | ----- | ------------ | ------------------- | ------------------- |
| normal   | ●     | W normie     | `#1a5a9e`/`#e6f0fa` | `#8dbdf0`/`#1b2c3f` |
| elevated | ▲     | Podwyższone  | `#7a4f00`/`#fdf1d6` | `#f0c25c`/`#3a2d0e` |
| high     | ◆     | Wysokie      | `#9c2b14`/`#fbe7e1` | `#f5a08a`/`#40201a` |
| critical | ■     | Wymaga uwagi | `#7a0f33`/`#f7e1ea` | `#f4a3c0`/`#3d1827` |

All pairs ≥ 6:1. Charts later use the same glyphs as marker shapes.

## Light and dark

- Default follows `prefers-color-scheme`. A header toggle (System / Jasny / Ciemny) sets `data-theme` on `<html>`;
  only the theme choice is persisted (localStorage – no tokens or personal data). `color-scheme` is set so native
  controls follow.
- Tokens are the only place colors are defined; components use `var(--…)` exclusively.

## Focus, keyboard, semantics

- Visible focus on every interactive element: `outline: 3px solid var(--focus); outline-offset: 2px` where
  `--focus` = accent (≥ 3:1 on bg and surface in both themes). Never `outline: none` without replacement.
- Skip-link as the first focusable element; landmarks: `header`, `nav[aria-label]`, `main#main`, `footer`.
- One `h1` per page; no skipped levels. Route changes move focus to `main` and update `document.title`.
- Forms: visible `<label>` for every field, `autocomplete` attributes, errors linked with `aria-describedby`, an
  error summary with `role="alert"`; no placeholder-as-label; paste is never blocked; password has a show toggle.
- Current page in nav marked with `aria-current="page"` and a non-color cue (underline + weight).

## Motion

- Minimal: 120–160 ms opacity/background transitions only. Under `prefers-reduced-motion: reduce` all transitions and
  animations are disabled (global rule in `base.css`). No parallax, no auto-playing anything. Skeleton shimmer later
  will be static under reduced motion.

## Safety copy

The disclaimer is rendered in the footer of every page (the shell, including auth screens):
„Informacje mają charakter orientacyjny. Aplikacja nie jest wyrobem medycznym i nie służy do diagnozy. Decyzje
zdrowotne konsultuj z lekarzem."

## Anti-patterns we reject

Purple gradients, hero banners, stat-card grids for their own sake, floating shadows, red/green-only status,
ambient animations, jargon ("anomalia" → "odchylenie"), dense tables on phones, modal-first flows.

## Charts and status in S10c

Chart series use `--chart-sbp` (teal) and `--chart-dia` (amber), distinguished by marker shape (circle vs diamond) and
line style (solid vs dashed), not by color alone. Threshold bands use the elevated status pair. Alert markers reuse the
status glyphs (● info, ▲ warning, ■ critical). Display statuses: Normal ● "W normie", Borderline ▲ "Na granicy normy",
Elevated ◆ "Podwyższone", Critical ■ "Wymaga uwagi".

## Alerts, Reports, Settings (S10d)

- **Alert severity** reuses the status shapes: ● Informacja, ▲ Ostrzeżenie, ■ Wymaga uwagi (glyph + text + color). The
  critical card has a 2 px outline, never a red fill. Evidence is a collapsed `<details>` list of labelled numbers.
- **Detector matrix** is a real `<table>` (caption, `scope` headers, totals in `<tfoot>`), cells carry glyph + count and
  hidden text ("Ostrzeżenie, 1 alert"); the scroll wrapper is keyboard-focusable and the first column is sticky.
- **Toasts** (`components/Announcer`): bottom-right/bottom on phones, polite vs assertive regions, errors persist until
  dismissed. Every async result (acknowledge, analysis queued, report requested/completed/failed, download, settings
  saved, export) goes through `useAnnounce()`.
- **Dialog** (`components/Dialog`): native `<dialog>`; destructive action is a solid danger button, "Anuluj" first.
- **Segmented** radio group for filters/ranges (arrow keys, ✓ cue besides color).
- **Settings**: the threshold block carries a permanent amber warning that the defaults come from literature and are not
  medical advice. The save button is not sticky, so it never covers a focused field (WCAG 2.4.11) or a toast.
- No new libraries.
