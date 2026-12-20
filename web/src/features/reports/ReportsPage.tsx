import { useEffect, useMemo, useRef } from 'react';
import { useQuery } from '@tanstack/react-query';
import { describeError } from '../../api/problem';
import {
  isTerminal,
  reportPollInterval,
  reportsQuery,
  settingsQuery,
  type ReportStatus,
} from '../../api/queries';
import { useAnnounce } from '../../components/Announcer';
import { Button } from '../../components/Button';
import { Notice } from '../../components/Notice';
import { Skeleton } from '../../components/Skeleton';
import { pl } from '../../i18n/pl';
import { todayIn } from '../../lib/dates';
import { ReportForm } from './ReportForm';
import { failureText, periodLabel } from './format';
import { ReportItem } from './ReportItem';
import styles from './Reports.module.css';

const t = pl.reports;

export default function ReportsPage() {
  const settings = useQuery(settingsQuery());
  const reports = useQuery(reportsQuery());
  const announce = useAnnounce();
  const tz = settings.data?.timeZoneId;
  const today = useMemo(() => (tz ? todayIn(tz) : undefined), [tz]);
  const seen = useRef(new Map<string, ReportStatus>());

  // Announce a report that reaches a terminal state while the page is open (no announcement on first load).
  const data = reports.data;
  useEffect(() => {
    if (!data) return;
    const known = seen.current;
    const first = known.size === 0;
    for (const r of data) {
      const before = known.get(r.id);
      if (!first && before && !isTerminal(before) && isTerminal(r.status)) {
        const period = periodLabel(r);
        if (r.status === 'completed') announce(t.announce(period, t.status.completed));
        else announce(`${t.announce(period, t.status.failed)} ${failureText(r)}`, 'error');
      }
      known.set(r.id, r.status);
    }
  }, [data, announce]);

  const polling = data !== undefined && reportPollInterval(data) !== false;

  return (
    <section aria-labelledby="reports-title">
      <h1 id="reports-title">{pl.pages.reports.title}</h1>
      <p className={styles.lead}>{t.lead}</p>
      <Notice tone="info" role="note">
        <p>
          <strong>{t.disclaimerTitle}.</strong> {t.disclaimer}
        </p>
        <p>{pl.disclaimer}</p>
      </Notice>

      {today ? <ReportForm today={today} /> : settings.isError ? null : <Skeleton />}
      {settings.isError ? (
        <div className={styles.stack}>
          <Notice>{`${pl.settings.loadFailed} ${describeError(settings.error)}`}</Notice>
          <Button onClick={() => void settings.refetch()}>{pl.errors.retry}</Button>
        </div>
      ) : null}

      <section aria-labelledby="reports-list-title" className={styles.listSection}>
        <div className={styles.listHead}>
          <h2 id="reports-list-title">{t.listTitle}</h2>
          <Button variant="secondary" onClick={() => void reports.refetch()} disabled={reports.isFetching}>
            {pl.common.refresh}
          </Button>
        </div>
        {polling ? <p className={styles.muted}>{t.polling}</p> : null}

        {reports.isError ? (
          <div className={styles.stack}>
            <Notice>{`${t.loadFailed} ${describeError(reports.error)}`}</Notice>
            <Button onClick={() => void reports.refetch()}>{pl.errors.retry}</Button>
          </div>
        ) : !data ? (
          <Skeleton />
        ) : data.length === 0 ? (
          <div className={styles.empty}>
            <p>{t.empty}</p>
            <p className={styles.muted}>{t.emptyHint}</p>
          </div>
        ) : (
          <ul className={styles.list} aria-label={t.listLabel}>
            {data.map((r) => (
              <ReportItem key={r.id} report={r} timeZone={tz ?? 'Europe/Warsaw'} />
            ))}
          </ul>
        )}
      </section>
    </section>
  );
}
