import type { ReportView } from '../../api/queries';
import { pl } from '../../i18n/pl';
import { formatDateYear } from '../../lib/dates';

const t = pl.reports;

export const periodLabel = (r: Pick<ReportView, 'from' | 'to'>) =>
  r.from === r.to ? formatDateYear(r.from) : t.period(formatDateYear(r.from), formatDateYear(r.to));

/** Plain-Polish reason for a failed report; internal codes and server text are never shown. */
export function failureText(r: Pick<ReportView, 'failureCode' | 'failedStep'>): string {
  if (r.failureCode === 'timed_out') return t.failure.timed_out;
  if (r.failureCode === 'step_faulted') {
    return t.failure.step_faulted(r.failedStep ? (t.step[r.failedStep] ?? null) : null);
  }
  return t.failure.generic;
}
