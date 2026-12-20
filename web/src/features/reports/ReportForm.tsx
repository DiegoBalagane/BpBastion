import { useRef, useState, type FormEvent } from 'react';
import { describeError } from '../../api/problem';
import { useRequestReport } from '../../api/queries';
import { useAnnounce } from '../../components/Announcer';
import { Button } from '../../components/Button';
import { Field } from '../../components/Field';
import { Notice } from '../../components/Notice';
import { pl } from '../../i18n/pl';
import { addDays } from '../../lib/dates';
import { validateReportRange, type RangeErrors } from './validation';
import styles from './Reports.module.css';

const t = pl.reports.form;

export function ReportForm({ today }: { today: string }) {
  const [from, setFrom] = useState(() => addDays(today, -29));
  const [to, setTo] = useState(today);
  const [errors, setErrors] = useState<RangeErrors>({});
  const [serverError, setServerError] = useState<string | null>(null);
  const request = useRequestReport();
  const announce = useAnnounce();
  const summaryRef = useRef<HTMLDivElement>(null);
  // One id per (from, to): a retry after a network failure re-sends the same id, so the server dedupes it.
  const attempt = useRef<{ sig: string; id: string } | null>(null);

  const preset = (days: number) => {
    setFrom(addDays(today, -(days - 1)));
    setTo(today);
    setErrors({});
  };

  const submit = (e: FormEvent) => {
    e.preventDefault();
    setServerError(null);
    const found = validateReportRange(from, to, today);
    setErrors(found);
    if (found.from || found.to) {
      queueMicrotask(() => summaryRef.current?.focus());
      return;
    }
    const sig = `${from}|${to}`;
    if (attempt.current?.sig !== sig) attempt.current = { sig, id: crypto.randomUUID() };
    request.mutate(
      { from, to, reportId: attempt.current.id },
      {
        onSuccess: () => {
          attempt.current = null;
          announce(pl.reports.requested);
        },
        onError: (err) => {
          const message = `${pl.reports.requestFailed} ${describeError(err)}`;
          setServerError(message);
          announce(message, 'error');
        },
      },
    );
  };

  const hasErrors = Boolean(errors.from ?? errors.to);

  return (
    <section aria-labelledby="report-form-title" className={styles.card}>
      <h2 id="report-form-title">{t.title}</h2>
      <form noValidate onSubmit={submit} className={styles.form}>
        {hasErrors ? (
          <div ref={summaryRef} tabIndex={-1} role="alert" className={styles.summary}>
            <Notice tone="error">
              <p>{t.summary}</p>
              <ul>
                {errors.from ? <li>{errors.from}</li> : null}
                {errors.to ? <li>{errors.to}</li> : null}
              </ul>
            </Notice>
          </div>
        ) : null}
        <p className={styles.muted}>{t.hint}</p>
        <div className={styles.dates}>
          <Field
            label={t.from}
            type="date"
            max={today}
            value={from}
            onChange={(e) => setFrom(e.target.value)}
            error={errors.from}
            autoComplete="off"
          />
          <Field
            label={t.to}
            type="date"
            max={today}
            value={to}
            onChange={(e) => setTo(e.target.value)}
            error={errors.to}
            autoComplete="off"
          />
        </div>
        <div className={styles.presets} role="group" aria-label={t.presets}>
          <Button variant="secondary" onClick={() => preset(30)}>
            {t.last30}
          </Button>
          <Button variant="secondary" onClick={() => preset(90)}>
            {t.last90}
          </Button>
        </div>
        {serverError ? <Notice tone="error">{serverError}</Notice> : null}
        <Button type="submit" disabled={request.isPending}>
          {request.isPending ? t.submitting : t.submit}
        </Button>
      </form>
    </section>
  );
}
