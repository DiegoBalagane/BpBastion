import { useMemo, useRef, useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import { describeError } from '../../api/problem';
import { alertListQuery, settingsQuery, useRunAnalysis, type AlertFilter } from '../../api/queries';
import { useAnnounce } from '../../components/Announcer';
import { Button } from '../../components/Button';
import { Notice } from '../../components/Notice';
import { Segmented } from '../../components/Segmented';
import { Skeleton } from '../../components/Skeleton';
import { pl } from '../../i18n/pl';
import { todayIn } from '../../lib/dates';
import { AlertCard } from './AlertCard';
import { ComparisonMatrix } from './ComparisonMatrix';
import styles from './Alerts.module.css';

const t = pl.alerts;
const PAGE = 20;
/** Server-side cap of one response (ListAlertsHandler.MaxAlerts). */
const SERVER_CAP = 200;
const FILTERS = [
  { value: 'open', label: t.filters.open },
  { value: 'acknowledged', label: t.filters.acknowledged },
  { value: 'all', label: t.filters.all },
] as const;
const EMPTY: Record<AlertFilter, string> = {
  open: t.emptyOpen,
  acknowledged: t.emptyAcknowledged,
  all: t.emptyAll,
};

export default function AlertsPage() {
  const [filter, setFilter] = useState<AlertFilter>('open');
  const [shown, setShown] = useState(PAGE);
  const settings = useQuery(settingsQuery());
  const alerts = useQuery(alertListQuery(filter));
  const run = useRunAnalysis();
  const announce = useAnnounce();
  const listRef = useRef<HTMLDivElement>(null);

  const tz = settings.data?.timeZoneId ?? 'Europe/Warsaw';
  const today = useMemo(() => todayIn(tz), [tz]);
  const items = alerts.data;

  const runNow = () =>
    run.mutate(undefined, {
      onSuccess: () => announce(t.run.accepted),
      onError: (e) => announce(`${t.run.failed} ${describeError(e)}`, 'error'),
    });

  return (
    <section aria-labelledby="alerts-title">
      <h1 id="alerts-title">{pl.pages.alerts.title}</h1>
      <p className={styles.lead}>{t.lead}</p>

      <section aria-labelledby="alerts-list-title" className={styles.section}>
        <h2 id="alerts-list-title">{t.listLabel}</h2>
        <div className={styles.toolbar}>
          <Segmented
            legend={t.filterLabel}
            options={FILTERS}
            value={filter}
            onChange={(f) => {
              setFilter(f);
              setShown(PAGE);
            }}
          />
          <p className={styles.count} role="status">
            {items ? t.count(items.length) : ''}
          </p>
        </div>

        <div ref={listRef} tabIndex={-1} className={styles.listBox} aria-busy={alerts.isFetching}>
          {alerts.isError ? (
            <div className={styles.stack}>
              <Notice>{`${t.loadFailed} ${describeError(alerts.error)}`}</Notice>
              <Button onClick={() => void alerts.refetch()}>{pl.errors.retry}</Button>
            </div>
          ) : !items ? (
            <div className={styles.skeletons}>
              <Skeleton />
              <Skeleton />
            </div>
          ) : items.length === 0 ? (
            <div className={styles.empty}>
              <p>{EMPTY[filter]}</p>
              {filter === 'open' ? <p className={styles.muted}>{t.emptyOpenHint}</p> : null}
            </div>
          ) : (
            <>
              <ul className={styles.list} aria-label={t.listLabel}>
                {items.slice(0, shown).map((a) => (
                  <AlertCard
                    key={a.id}
                    alert={a}
                    timeZone={tz}
                    onAcknowledged={() => listRef.current?.focus()}
                  />
                ))}
              </ul>
              {items.length > shown ? (
                <Button variant="secondary" onClick={() => setShown((n) => n + PAGE)}>
                  {t.showMore(items.length - shown)}
                </Button>
              ) : null}
              {items.length >= SERVER_CAP ? <p className={styles.muted}>{t.capNote(SERVER_CAP)}</p> : null}
            </>
          )}
        </div>
      </section>

      <section aria-labelledby="alerts-run-title" className={styles.section}>
        <h2 id="alerts-run-title">{t.run.title}</h2>
        <p className={styles.muted}>{t.run.lead}</p>
        <Button onClick={runNow} disabled={run.isPending}>
          {run.isPending ? t.run.running : t.run.button}
        </Button>
      </section>

      <ComparisonMatrix today={today} />
    </section>
  );
}
