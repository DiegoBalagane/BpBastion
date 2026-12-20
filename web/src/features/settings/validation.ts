import { pl } from '../../i18n/pl';

/** Safe bounds of the Domain (`ThresholdProfile.Bounds`); the server stays authoritative. */
export const BOUNDS = {
  normalSys: [100, 140],
  normalDia: [60, 90],
  elevatedSys: [100, 160],
  elevatedDia: [60, 100],
  criticalSys: [160, 200],
  criticalDia: [100, 120],
} as const;

export const MAX_GRACE = 480;

export interface FormValues {
  timeZoneId: string;
  morning: string;
  evening: string;
  grace: string;
  normalSys: string;
  normalDia: string;
  elevatedSys: string;
  elevatedDia: string;
  criticalSys: string;
  criticalDia: string;
  reminderOptOut: boolean;
  displayName: string;
  email: string;
  currentPassword: string;
}

export type FieldName = keyof FormValues;
export type Errors = Partial<Record<FieldName, string>>;

const INT = /^\d{1,4}$/;
const EMAIL = /^[^\s@]+@[^\s@]+\.[^\s@]+$/;

export function validateSettings(
  v: FormValues,
  opts: { zones: ReadonlySet<string>; originalZone: string; originalEmail: string },
): Errors {
  const e: Errors = {};
  const s = pl.settings;

  if (!opts.zones.has(v.timeZoneId) && v.timeZoneId !== opts.originalZone) {
    e.timeZoneId = s.timeZoneErrors.invalid;
  }

  if (!v.morning) e.morning = s.scheduleErrors.required;
  if (!v.evening) e.evening = s.scheduleErrors.required;
  if (v.morning && v.evening && v.morning >= v.evening) e.evening = s.scheduleErrors.order;

  const grace = v.grace.trim();
  if (!INT.test(grace) || Number(grace) > MAX_GRACE) e.grace = s.scheduleErrors.grace;

  const numeric = {} as Record<keyof typeof BOUNDS, number>;
  for (const key of Object.keys(BOUNDS) as (keyof typeof BOUNDS)[]) {
    const raw = v[key].trim();
    const [min, max] = BOUNDS[key];
    if (!INT.test(raw)) e[key] = s.thresholdErrors.required;
    else {
      numeric[key] = Number(raw);
      if (numeric[key] < min || numeric[key] > max) e[key] = s.thresholdErrors.range(min, max);
    }
  }
  const ordered = (n: number | undefined, el: number | undefined, cr: number | undefined) =>
    n === undefined || el === undefined || cr === undefined || (n <= el && el < cr);
  if (
    !e.normalSys &&
    !e.elevatedSys &&
    !e.criticalSys &&
    !ordered(numeric.normalSys, numeric.elevatedSys, numeric.criticalSys)
  ) {
    e.elevatedSys = s.thresholdErrors.order;
  }
  if (
    !e.normalDia &&
    !e.elevatedDia &&
    !e.criticalDia &&
    !ordered(numeric.normalDia, numeric.elevatedDia, numeric.criticalDia)
  ) {
    e.elevatedDia = s.thresholdErrors.order;
  }

  const name = v.displayName.trim();
  if (name.length < 1 || name.length > 80) e.displayName = s.accountErrors.name;
  const email = v.email.trim();
  if (!EMAIL.test(email) || email.length > 254) e.email = s.accountErrors.email;
  else if (email.toLowerCase() !== opts.originalEmail.toLowerCase() && !v.currentPassword) {
    e.currentPassword = s.accountErrors.password;
  }
  return e;
}
