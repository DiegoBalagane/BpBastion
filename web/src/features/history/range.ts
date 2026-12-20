import { addDays, isIsoDate, toDayNumber } from '../../lib/dates';
import { pl } from '../../i18n/pl';

const t = pl.history;
export const MAX_RANGE_DAYS = 1827;

export type Preset = '7' | '30' | '90' | 'custom';
export const PRESETS: { value: Preset; label: string }[] = [
  { value: '7', label: t.days7 },
  { value: '30', label: t.days30 },
  { value: '90', label: t.days90 },
  { value: 'custom', label: t.custom },
];

export function isValidRange(from: string, to: string, today: string): boolean {
  return (
    isIsoDate(from) &&
    isIsoDate(to) &&
    from <= to &&
    to <= today &&
    toDayNumber(to) - toDayNumber(from) + 1 <= MAX_RANGE_DAYS
  );
}

export function presetRange(preset: Exclude<Preset, 'custom'>, today: string) {
  return { from: addDays(today, -(Number(preset) - 1)), to: today };
}
