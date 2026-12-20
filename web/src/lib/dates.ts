/** Calendar-date helpers. Dates are ISO `yyyy-MM-dd` strings in the user's zone; no Date objects leak out. */

const MS_PER_DAY = 86_400_000;

/** Today's calendar date in an IANA zone (the server decides "today" in the same zone). */
export function todayIn(timeZone: string, now: Date = new Date()): string {
  try {
    return new Intl.DateTimeFormat('en-CA', {
      timeZone,
      year: 'numeric',
      month: '2-digit',
      day: '2-digit',
    }).format(now);
  } catch {
    return now.toISOString().slice(0, 10); // unknown zone id: fall back to UTC rather than crash
  }
}

/** Days since 1970-01-01 for an ISO date (UTC arithmetic: immune to DST). */
export function toDayNumber(iso: string): number {
  return Math.round(Date.parse(`${iso}T00:00:00Z`) / MS_PER_DAY);
}

export function fromDayNumber(n: number): string {
  return new Date(n * MS_PER_DAY).toISOString().slice(0, 10);
}

export function addDays(iso: string, days: number): string {
  return fromDayNumber(toDayNumber(iso) + days);
}

export function isIsoDate(value: string | null | undefined): value is string {
  return typeof value === 'string' && /^\d{4}-\d{2}-\d{2}$/.test(value) && !Number.isNaN(Date.parse(value));
}

const longFmt = new Intl.DateTimeFormat('pl-PL', {
  weekday: 'long',
  day: 'numeric',
  month: 'long',
  year: 'numeric',
  timeZone: 'UTC',
});
const shortFmt = new Intl.DateTimeFormat('pl-PL', { day: 'numeric', month: 'short', timeZone: 'UTC' });
const mediumFmt = new Intl.DateTimeFormat('pl-PL', {
  weekday: 'short',
  day: 'numeric',
  month: 'short',
  year: 'numeric',
  timeZone: 'UTC',
});

const dayYearFmt = new Intl.DateTimeFormat('pl-PL', {
  day: 'numeric',
  month: 'short',
  year: 'numeric',
  timeZone: 'UTC',
});

const at = (iso: string) => new Date(`${iso}T00:00:00Z`);
export const formatDateLong = (iso: string) => longFmt.format(at(iso));
export const formatDateYear = (iso: string) => dayYearFmt.format(at(iso));
export const formatDateShort = (iso: string) => shortFmt.format(at(iso));
export const formatDateMedium = (iso: string) => mediumFmt.format(at(iso));

/** "07:00:00" -> "07:00". */
export const formatTime = (t: string) => t.slice(0, 5);

/** A UTC instant as local date and time in the user's IANA zone, e.g. "20 gru 2026, 14:05". */
export function formatInstant(iso: string, timeZone: string): string {
  const date = new Date(iso);
  if (Number.isNaN(date.getTime())) return iso;
  try {
    return new Intl.DateTimeFormat('pl-PL', { dateStyle: 'medium', timeStyle: 'short', timeZone }).format(
      date,
    );
  } catch {
    return new Intl.DateTimeFormat('pl-PL', { dateStyle: 'medium', timeStyle: 'short' }).format(date);
  }
}
