import { memo, useMemo, useState } from 'react';
import { Button } from '../../components/Button';
import type { AlertView, HistoryView, SessionPoint } from '../../api/queries';
import { formatDateMedium } from '../../lib/dates';
import { pl } from '../../i18n/pl';
import styles from './History.module.css';

const t = pl.history;
const PAGE = 60;
const nf = new Intl.NumberFormat('pl-PL', { maximumFractionDigits: 1 });
const pair = (s: number, d: number) => `${nf.format(s)}/${nf.format(d)}`;

interface Row {
  date: string;
  morning: SessionPoint | undefined;
  evening: SessionPoint | undefined;
  rolling: string | null;
  alerts: AlertView[];
}

function SessionCell({ s }: { s: SessionPoint | undefined }) {
  if (!s) return <>{t.none}</>;
  return (
    <>
      <strong>{pair(s.systolic, s.diastolic)}</strong>
      {s.pulse != null ? ` · ${nf.format(s.pulse)}` : ''}
      <span className={styles.cellMuted}> ({t.readingsN(s.readingCount)})</span>
    </>
  );
}

/** Accessible alternative to the chart: the same numbers as a real table, newest day first. */
export const HistoryTable = memo(function HistoryTable({
  history,
  alertsByDate,
}: {
  history: HistoryView;
  alertsByDate: Map<string, AlertView[]>;
}) {
  const [shown, setShown] = useState(PAGE);
  const rows = useMemo<Row[]>(() => {
    const rolling = new Map(history.days.map((d) => [d.date, d] as const));
    const byDay = new Map<string, Row>();
    for (const s of history.sessions) {
      const row =
        byDay.get(s.date) ??
        (() => {
          const d = rolling.get(s.date);
          const r: Row = {
            date: s.date,
            morning: undefined,
            evening: undefined,
            rolling: d ? pair(d.rollingSystolic, d.rollingDiastolic) : null,
            alerts: alertsByDate.get(s.date) ?? [],
          };
          byDay.set(s.date, r);
          return r;
        })();
      if (s.slot === 'morning') row.morning = s;
      else row.evening = s;
    }
    return [...byDay.values()].sort((a, b) => (a.date < b.date ? 1 : -1));
  }, [history, alertsByDate]);

  const visible = rows.slice(0, shown);
  return (
    <div>
      <p className={styles.figcaption} aria-hidden="true">
        {t.tableCaption}
      </p>
      {/* Focusable so keyboard users can scroll the wide table (WCAG 2.1.1). */}
      {/* eslint-disable-next-line jsx-a11y/no-noninteractive-tabindex */}
      <div className={styles.tableWrap} role="region" aria-label={t.chartTitle} tabIndex={0}>
        <table className={styles.table}>
          <caption className={styles.srOnly}>{t.tableCaption}</caption>
          <thead>
            <tr>
              <th scope="col">{t.colDate}</th>
              <th scope="col">{t.colMorning}</th>
              <th scope="col">{t.colEvening}</th>
              <th scope="col">{t.colRolling}</th>
              <th scope="col">{t.colAlerts}</th>
            </tr>
          </thead>
          <tbody>
            {visible.map((r) => (
              <tr key={r.date}>
                <th scope="row">{formatDateMedium(r.date)}</th>
                <td>
                  <SessionCell s={r.morning} />
                </td>
                <td>
                  <SessionCell s={r.evening} />
                </td>
                <td>{r.rolling ?? t.none}</td>
                <td>{r.alerts.length > 0 ? t.alertCount(r.alerts.length) : t.none}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
      {rows.length > shown ? (
        <Button variant="secondary" onClick={() => setShown((n) => n + PAGE)}>
          {t.showMore(rows.length - shown)}
        </Button>
      ) : null}
    </div>
  );
});
