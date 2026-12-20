import { useId, useMemo, useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import { describeError } from '../../api/problem';
import { comparisonQuery, type AlertSeverity } from '../../api/queries';
import { Button } from '../../components/Button';
import { Notice } from '../../components/Notice';
import { Segmented } from '../../components/Segmented';
import { Skeleton } from '../../components/Skeleton';
import { pl } from '../../i18n/pl';
import { addDays, formatDateMedium, formatDateYear } from '../../lib/dates';
import type { StatusKind } from '../../lib/classification';
import { STATUS_GLYPH } from '../../lib/statusGlyph';
import { detectorName } from './labels';
import styles from './Alerts.module.css';

const t = pl.alerts.compare;
const GLYPH: Record<AlertSeverity, StatusKind> = {
  info: 'normal',
  warning: 'borderline',
  critical: 'critical',
};
const RANGES = [
  { value: '14', label: t.days14 },
  { value: '30', label: t.days30 },
  { value: '90', label: t.days90 },
] as const;

/** Day × detector matrix (US-4/5.8). A real table: row and column headers, a caption, text in every cell. */
export function ComparisonMatrix({ today }: { today: string }) {
  const [days, setDays] = useState<(typeof RANGES)[number]['value']>('30');
  const from = addDays(today, -(Number(days) - 1));
  const query = useQuery(comparisonQuery(from, today));
  const captionId = useId();
  const data = query.data;

  const rows = useMemo(
    () => (data ? [...data.days].sort((a, b) => b.date.localeCompare(a.date)) : []),
    [data],
  );

  return (
    <section aria-labelledby="compare-title" className={styles.section}>
      <h2 id="compare-title">{t.title}</h2>
      <p className={styles.muted}>{t.lead}</p>
      <div className={styles.toolbar}>
        <Segmented legend={t.range} options={RANGES} value={days} onChange={setDays} />
      </div>

      {query.isError ? (
        <div className={styles.stack}>
          <Notice>{`${t.loadFailed} ${describeError(query.error)}`}</Notice>
          <Button onClick={() => void query.refetch()}>{pl.errors.retry}</Button>
        </div>
      ) : !data ? (
        <Skeleton />
      ) : data.detectors.length === 0 || rows.length === 0 ? (
        <div className={styles.empty} role="status">
          <p>{t.empty}</p>
        </div>
      ) : (
        <>
          <p className={styles.muted}>{t.legend}</p>
          {/* Scrollable region must be keyboard-focusable (WCAG 2.1.1) so a wide table can be panned without a mouse. */}
          {/* eslint-disable jsx-a11y/no-noninteractive-tabindex */}
          <div
            className={styles.scroll}
            role="region"
            aria-labelledby={captionId}
            tabIndex={0}
            aria-busy={query.isFetching}
          >
            {/* eslint-enable jsx-a11y/no-noninteractive-tabindex */}
            <table className={styles.matrix}>
              <caption id={captionId}>
                {t.caption(formatDateYear(data.from), formatDateYear(data.to))}
              </caption>
              <thead>
                <tr>
                  <th scope="col">{t.colDay}</th>
                  {data.detectors.map((d) => (
                    <th key={d} scope="col">
                      {detectorName(d)}
                      <span className={styles.colId}>{d}</span>
                    </th>
                  ))}
                </tr>
              </thead>
              <tbody>
                {rows.map((row) => (
                  <tr key={row.date}>
                    <th scope="row">{formatDateMedium(row.date)}</th>
                    {data.detectors.map((d) => {
                      const cell = row.detectors[d];
                      return (
                        <td key={d}>
                          {cell ? (
                            <span className={`${styles.cell} ${styles[`cell_${GLYPH[cell.severity]}`]}`}>
                              <span aria-hidden="true">
                                {STATUS_GLYPH[GLYPH[cell.severity]]} {cell.alerts}
                              </span>
                              <span className={styles.srOnly}>
                                {t.cellFound(pl.alerts.severity[cell.severity], cell.alerts)}
                              </span>
                            </span>
                          ) : (
                            <span className={styles.none}>
                              <span aria-hidden="true">—</span>
                              <span className={styles.srOnly}>{t.cellNone}</span>
                            </span>
                          )}
                        </td>
                      );
                    })}
                  </tr>
                ))}
              </tbody>
              <tfoot>
                <tr>
                  <th scope="row">{t.totals}</th>
                  {data.detectors.map((d) => {
                    const total = data.totals.find((x) => x.detectorId === d);
                    return <td key={d}>{total ? t.totalsCell(total.daysFlagged, total.alerts) : '—'}</td>;
                  })}
                </tr>
              </tfoot>
            </table>
          </div>
          <p className={styles.muted}>{t.scrollHint}</p>
        </>
      )}
    </section>
  );
}
