import { memo } from 'react';
import { StatusBadge } from '../../components/StatusBadge';
import type { StatsSummary, Variability } from '../../api/queries';
import { formatDateShort } from '../../lib/dates';
import { pl } from '../../i18n/pl';
import styles from './History.module.css';

const t = pl.history.stats;
const nf = new Intl.NumberFormat('pl-PL', { maximumFractionDigits: 1 });
const pair = (s: number | null, d: number | null) =>
  s === null || d === null ? pl.history.none : `${nf.format(s)}/${nf.format(d)}`;

type Home = StatsSummary['last7Days'];

function HomeAverage({ title, avg }: { title: string; avg: Home }) {
  const has = avg.systolic !== null && avg.diastolic !== null;
  // Completeness arrives as a 0–1 share of the protocol's readings.
  const pct = Math.round(Math.min(1, Math.max(0, avg.completeness)) * 100);
  return (
    <section className={styles.statCard} aria-label={title}>
      <h3>{title}</h3>
      <p className={styles.dates}>
        {formatDateShort(avg.windowStart)} – {formatDateShort(avg.windowEnd)}
      </p>
      {has ? (
        <>
          <p className={styles.bigValue}>
            {pair(avg.systolic, avg.diastolic)} <span className={styles.unit}>{pl.today.unit}</span>
          </p>
          <p className={styles.badges}>
            {avg.classification ? <StatusBadge kind={avg.classification} /> : null}
            {avg.isPreliminary ? (
              <span className={styles.prelim} title={t.preliminaryHelp}>
                {t.preliminary}
              </span>
            ) : null}
          </p>
          {avg.isPreliminary ? <p className={styles.help}>{t.preliminaryHelp}</p> : null}
        </>
      ) : (
        <p className={styles.help}>{t.noAverage}</p>
      )}
      <p className={styles.help}>
        {t.completeness}: <strong>{t.completenessOf(pct)}</strong> {t.included(avg.includedReadingCount)}
      </p>
      {avg.excludedDate ? (
        <p className={styles.help}>{t.firstDayExcluded(formatDateShort(avg.excludedDate))}</p>
      ) : null}
    </section>
  );
}

/** Summary stats for the selected range (S04b `/stats/*`), with BR-6 "wstępne" and BR-8 "za mało danych". */
export const StatsPanel = memo(function StatsPanel({
  summary,
  variability,
}: {
  summary: StatsSummary;
  variability: Variability | undefined;
}) {
  const r = summary.range;
  const pc = summary.percentiles;
  const c = summary.classes;
  return (
    <section aria-labelledby="stats-title" className={styles.stats}>
      <h2 id="stats-title">{t.title}</h2>
      <div className={styles.statGrid}>
        <HomeAverage title={t.last7} avg={summary.last7Days} />
        <HomeAverage title={t.last30} avg={summary.last30Days} />
      </div>

      <h3>{t.rangeTitle}</h3>
      <dl className={styles.dl}>
        <div>
          <dt>{t.days}</dt>
          <dd>{r.daysWithData}</dd>
        </div>
        <div>
          <dt>{t.sessions}</dt>
          <dd>{r.sessionCount}</dd>
        </div>
        <div>
          <dt>{t.readings}</dt>
          <dd>{r.readingCount}</dd>
        </div>
        <div>
          <dt>{t.average}</dt>
          <dd>
            {pair(r.systolic, r.diastolic)} {pl.today.unit}
          </dd>
        </div>
        <div>
          <dt>{t.pulse}</dt>
          <dd>{r.pulse === null ? pl.history.none : nf.format(r.pulse)}</dd>
        </div>
        <div>
          <dt>{t.pulsePressure}</dt>
          <dd>{r.pulsePressure === null ? pl.history.none : nf.format(r.pulsePressure)}</dd>
        </div>
        <div>
          <dt>{t.mornEveDiff}</dt>
          <dd>
            {r.morningEveningSystolicDiff === null
              ? pl.history.none
              : `${nf.format(r.morningEveningSystolicDiff)} ${pl.today.unit}`}
            <span className={styles.cellMuted}> ({t.mornEveNote(r.daysWithBothSlots)})</span>
          </dd>
        </div>
      </dl>

      <h3>{t.percentiles}</h3>
      {pc.systolic && pc.diastolic ? (
        <table className={styles.miniTable}>
          <thead>
            <tr>
              <td />
              <th scope="col">{t.p10}</th>
              <th scope="col">{t.p50}</th>
              <th scope="col">{t.p90}</th>
            </tr>
          </thead>
          <tbody>
            <tr>
              <th scope="row">{pl.history.systolic}</th>
              <td>{nf.format(pc.systolic.p10)}</td>
              <td>{nf.format(pc.systolic.p50)}</td>
              <td>{nf.format(pc.systolic.p90)}</td>
            </tr>
            <tr>
              <th scope="row">{pl.history.diastolic}</th>
              <td>{nf.format(pc.diastolic.p10)}</td>
              <td>{nf.format(pc.diastolic.p50)}</td>
              <td>{nf.format(pc.diastolic.p90)}</td>
            </tr>
          </tbody>
        </table>
      ) : (
        <p className={styles.help}>{pl.history.none}</p>
      )}

      <h3>{t.classes}</h3>
      <ul className={styles.classes}>
        <li>
          <StatusBadge kind="normal" /> <span>{c.normal}</span>
        </li>
        <li>
          <StatusBadge kind="borderline" /> <span>{c.borderline}</span>
        </li>
        <li>
          <StatusBadge kind="elevated" /> <span>{c.elevated}</span>
        </li>
      </ul>

      <h3>{t.variability}</h3>
      {!variability ? (
        <p className={styles.help}>{pl.a11y.loading}</p>
      ) : variability.status === 'insufficientData' || !variability.systolic || !variability.diastolic ? (
        <p className={styles.help} role="status">
          {t.variabilityNeed(variability.daysWithData, variability.minimumDays)}
        </p>
      ) : (
        <table className={styles.miniTable}>
          <thead>
            <tr>
              <td />
              <th scope="col">
                <abbr title={t.sd}>SD</abbr>
              </th>
              <th scope="col">
                <abbr title={t.cv}>CV</abbr>
              </th>
              <th scope="col">
                <abbr title={t.arv}>ARV</abbr>
              </th>
            </tr>
          </thead>
          <tbody>
            {(
              [
                ['systolic', pl.history.systolic],
                ['diastolic', pl.history.diastolic],
              ] as const
            ).map(([k, label]) => {
              const v = variability[k];
              return v ? (
                <tr key={k}>
                  <th scope="row">{label}</th>
                  <td>{nf.format(v.sd)}</td>
                  <td>{nf.format(v.cv)}%</td>
                  <td>{nf.format(v.arv)}</td>
                </tr>
              ) : null;
            })}
          </tbody>
        </table>
      )}
      {variability?.status === 'ok' ? <p className={styles.help}>{t.variabilityLegend}</p> : null}
    </section>
  );
});
