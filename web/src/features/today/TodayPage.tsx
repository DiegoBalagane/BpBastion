import { useQuery } from '@tanstack/react-query';
import { useMemo } from 'react';
import { Button } from '../../components/Button';
import { Notice } from '../../components/Notice';
import { Skeleton } from '../../components/Skeleton';
import { STATUS_GLYPH } from '../../lib/statusGlyph';
import { describeError } from '../../api/problem';
import { dayQuery, settingsQuery } from '../../api/queries';
import { isCritical } from '../../lib/classification';
import { formatDateLong, todayIn } from '../../lib/dates';
import { pl } from '../../i18n/pl';
import { SlotCard } from './SlotCard';
import styles from './Today.module.css';

export default function TodayPage() {
  const settings = useQuery(settingsQuery());
  const tz = settings.data?.timeZoneId;
  const today = useMemo(() => (tz ? todayIn(tz) : undefined), [tz]);
  const day = useQuery({ ...dayQuery(today ?? ''), enabled: today !== undefined });

  const thresholds = settings.data?.thresholds;
  const critical = useMemo(() => {
    if (!day.data || !thresholds) return [];
    return day.data.slots.flatMap((s) =>
      s.readings
        .filter((r) => isCritical(r.systolic, r.diastolic, thresholds))
        .map((r) => `${r.systolic}/${r.diastolic}`),
    );
  }, [day.data, thresholds]);

  const failed = settings.error ?? day.error;
  const retry = () => {
    void settings.refetch();
    void day.refetch();
  };

  return (
    <section aria-labelledby="today-title">
      <h1 id="today-title">{pl.pages.today.title}</h1>
      {today ? (
        <p className={styles.date}>{formatDateLong(today)}</p>
      ) : (
        <p className={styles.date}>{pl.today.lead}</p>
      )}

      {critical.length > 0 ? <CriticalBanner values={critical} /> : null}

      {failed ? (
        <div className={styles.stack}>
          <Notice tone="error">{`${pl.today.loadFailed} ${describeError(failed)}`}</Notice>
          <Button onClick={retry}>{pl.errors.retry}</Button>
        </div>
      ) : !day.data || !thresholds || !today ? (
        <div className={styles.grid}>
          <Skeleton />
          <Skeleton />
        </div>
      ) : (
        <div className={styles.grid}>
          {day.data.slots.map((s) => (
            <SlotCard key={s.slot} slot={s} date={day.data.date} today={today} thresholds={thresholds} />
          ))}
        </div>
      )}
    </section>
  );
}

/** BR-7: prominent, calm and actionable. Derived from the stored readings, so it survives a reload. */
function CriticalBanner({ values }: { values: string[] }) {
  return (
    <section role="alert" className={styles.critical} aria-labelledby="critical-title">
      <h2 id="critical-title">
        <span aria-hidden="true">{STATUS_GLYPH.critical} </span>
        {pl.today.critical.title}
      </h2>
      <p className={styles.criticalBody}>{pl.today.critical.body}</p>
      <p>
        {pl.today.critical.detail(values.join(', '))}{' '}
        <a href="tel:112" className={styles.call}>
          112
        </a>
      </p>
    </section>
  );
}
