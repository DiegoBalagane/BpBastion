import { useQuery } from '@tanstack/react-query';
import { Suspense, lazy, useMemo } from 'react';
import { useSearchParams } from 'react-router';
import { Button } from '../../components/Button';
import { Notice } from '../../components/Notice';
import { Skeleton } from '../../components/Skeleton';
import { describeError } from '../../api/problem';
import { alertsQuery, historyQuery, settingsQuery, summaryQuery, variabilityQuery } from '../../api/queries';
import { formatDateYear, todayIn } from '../../lib/dates';
import { STATUS_GLYPH } from '../../lib/statusGlyph';
import { pl } from '../../i18n/pl';
import { buildChartModel, groupAlerts } from './model';
import { HistoryTable } from './HistoryTable';
import { RangeSelector } from './RangeSelector';
import { isValidRange, presetRange, type Preset } from './range';
import { StatsPanel } from './StatsPanel';
import styles from './History.module.css';

// recharts is the heaviest dependency: fetched only when the chart view is shown.
const HistoryChart = lazy(() => import('./HistoryChart'));

const t = pl.history;

export default function HistoryPage() {
  const [params, setParams] = useSearchParams();
  const settings = useQuery(settingsQuery());
  const tz = settings.data?.timeZoneId;
  const today = useMemo(() => (tz ? todayIn(tz) : undefined), [tz]);

  const rawPreset = params.get('zakres');
  const preset: Preset = rawPreset === '7' || rawPreset === '90' || rawPreset === 'custom' ? rawPreset : '30';
  const view = params.get('widok') === 'tabela' ? 'table' : 'chart';

  const range = useMemo(() => {
    if (!today) return undefined;
    if (preset === 'custom') {
      const from = params.get('od') ?? '';
      const to = params.get('do') ?? '';
      return isValidRange(from, to, today) ? { from, to } : undefined;
    }
    return presetRange(preset, today);
  }, [preset, params, today]);

  const enabled = range !== undefined;
  const from = range?.from ?? '';
  const to = range?.to ?? '';
  const history = useQuery({ ...historyQuery(from, to), enabled });
  const summary = useQuery({ ...summaryQuery(from, to), enabled });
  const variability = useQuery({ ...variabilityQuery(from, to), enabled });
  const alerts = useQuery({ ...alertsQuery(), enabled });

  const alertsByDate = useMemo(() => groupAlerts(alerts.data, from, to), [alerts.data, from, to]);
  const th = settings.data?.thresholds;
  const model = useMemo(
    () =>
      history.data && th
        ? buildChartModel(history.data, alertsByDate, from, to, [
            th.normalSystolicBelow,
            th.elevatedSystolicFrom,
            th.normalDiastolicBelow,
            th.elevatedDiastolicFrom,
          ])
        : undefined,
    [history.data, alertsByDate, from, to, th],
  );

  const update = (mutate: (p: URLSearchParams) => void) =>
    setParams(
      (prev) => {
        const next = new URLSearchParams(prev);
        mutate(next);
        return next;
      },
      { replace: true },
    );

  const failed = settings.error ?? history.error;
  const retry = () => {
    void settings.refetch();
    void history.refetch();
    void summary.refetch();
  };
  const empty = history.data !== undefined && history.data.sessions.length === 0;

  return (
    <section aria-labelledby="history-title">
      <h1 id="history-title">{pl.pages.history.title}</h1>
      <p className={styles.lead}>{t.lead}</p>

      {today ? (
        <RangeSelector
          key={`${preset}-${from}-${to}`}
          preset={preset}
          from={from || presetRange('30', today).from}
          to={to || today}
          today={today}
          onPreset={(p) =>
            update((n) => {
              n.set('zakres', p);
              n.delete('od');
              n.delete('do');
            })
          }
          onOpenCustom={() =>
            update((n) => {
              const base = range ?? presetRange('30', today);
              n.set('zakres', 'custom');
              n.set('od', base.from);
              n.set('do', base.to);
            })
          }
          onCustom={(f, e) =>
            update((n) => {
              n.set('zakres', 'custom');
              n.set('od', f);
              n.set('do', e);
            })
          }
        />
      ) : null}

      {today && !range ? <Notice tone="error">{t.invalidRange}</Notice> : null}

      {failed ? (
        <div className={styles.stack}>
          <Notice tone="error">{`${t.loadFailed} ${describeError(failed)}`}</Notice>
          <Button onClick={retry}>{pl.errors.retry}</Button>
        </div>
      ) : !range || !history.data || !th ? (
        range || !today ? (
          <Skeleton size="chart" />
        ) : null
      ) : empty ? (
        <div className={styles.empty} role="status">
          <p>{t.empty}</p>
          <p className={styles.help}>{t.emptyHint}</p>
        </div>
      ) : (
        <>
          <div className={styles.viewBar}>
            <h2 className={styles.chartTitle}>{t.chartTitle}</h2>
            <fieldset className={styles.segment}>
              <legend className={styles.srOnly}>{t.view}</legend>
              <div className={styles.segmentRow}>
                {(['chart', 'table'] as const).map((v) => (
                  <label key={v} className={styles.segmentItem}>
                    <input
                      type="radio"
                      name="view"
                      value={v}
                      checked={view === v}
                      onChange={() =>
                        update((n) => (v === 'table' ? n.set('widok', 'tabela') : n.delete('widok')))
                      }
                    />
                    <span>{v === 'chart' ? t.viewChart : t.viewTable}</span>
                  </label>
                ))}
              </div>
            </fieldset>
          </div>

          {view === 'chart' && model ? (
            <figure className={styles.figure}>
              <figcaption className={styles.figcaption}>
                {t.chartSummary(history.data.sessions.length, formatDateYear(from), formatDateYear(to))}{' '}
                {t.chartKeyboard}
              </figcaption>
              <ul className={styles.legend} aria-label={t.chartTitle}>
                <li>
                  <span className={styles.keySbp} aria-hidden="true" />
                  {t.systolic}
                </li>
                <li>
                  <span className={styles.keyDbp} aria-hidden="true" />
                  {t.diastolic}
                </li>
                <li>
                  <span className={styles.keyLine} aria-hidden="true" />
                  {t.rolling}
                </li>
                <li>
                  <span className={styles.keyBand} aria-hidden="true" />
                  {t.bandsDetail(
                    th.normalSystolicBelow,
                    th.elevatedSystolicFrom,
                    th.normalDiastolicBelow,
                    th.elevatedDiastolicFrom,
                  )}
                </li>
                {model.alertMarks.length > 0 ? (
                  <li>
                    <span aria-hidden="true" className={styles.legendAlert}>
                      {STATUS_GLYPH.borderline}
                    </span>{' '}
                    {t.alertMarker}
                  </li>
                ) : null}
              </ul>
              <Suspense fallback={<Skeleton size="chart" />}>
                <HistoryChart model={model} thresholds={th} />
              </Suspense>
            </figure>
          ) : (
            <HistoryTable history={history.data} alertsByDate={alertsByDate} />
          )}

          {summary.error ? (
            <Notice tone="error">{`${t.stats.loadFailed} ${describeError(summary.error)}`}</Notice>
          ) : summary.data ? (
            <StatsPanel summary={summary.data} variability={variability.data} />
          ) : (
            <Skeleton />
          )}
        </>
      )}
    </section>
  );
}
