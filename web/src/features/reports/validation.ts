import { pl } from '../../i18n/pl';
import { addDays, isIsoDate, toDayNumber } from '../../lib/dates';

/** Mirrors the server defaults (`Reports:MaxRangeDays` 366, history limit 5 years); the server stays authoritative. */
export const MAX_REPORT_DAYS = 366;
const MAX_AGE_DAYS = 1827;

export interface RangeErrors {
  from?: string;
  to?: string;
}

export function validateReportRange(from: string, to: string, today: string): RangeErrors {
  const e = pl.reports.form.errors;
  const errors: RangeErrors = {};
  if (!isIsoDate(from)) errors.from = e.required;
  else if (from > today) errors.from = e.future;
  else if (from < addDays(today, -MAX_AGE_DAYS)) errors.from = e.tooOld;

  if (!isIsoDate(to)) errors.to = e.required;
  else if (to > today) errors.to = e.future;

  if (!errors.from && !errors.to) {
    if (from > to) errors.to = e.inverted;
    else if (toDayNumber(to) - toDayNumber(from) + 1 > MAX_REPORT_DAYS) errors.to = e.tooLong;
  }
  return errors;
}
