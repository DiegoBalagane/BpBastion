import { memo } from 'react';
import {
  CartesianGrid,
  ComposedChart,
  Line,
  ReferenceArea,
  ReferenceDot,
  ReferenceLine,
  ResponsiveContainer,
  Tooltip,
  XAxis,
  YAxis,
} from 'recharts';
import type { Settings } from '../../api/queries';
import { formatDateMedium, formatDateShort } from '../../lib/dates';
import { STATUS_GLYPH } from '../../lib/statusGlyph';
import { pl } from '../../i18n/pl';
import { tickDate, type ChartModel, type ChartPoint } from './model';
import styles from './History.module.css';

const t = pl.history;
const SEVERITY_GLYPH = {
  info: STATUS_GLYPH.normal,
  warning: STATUS_GLYPH.borderline,
  critical: STATUS_GLYPH.critical,
} as const;
const SEVERITY_LABEL = { info: 'informacja', warning: 'ostrzeżenie', critical: 'wymaga uwagi' } as const;
const nf = new Intl.NumberFormat('pl-PL', { maximumFractionDigits: 1 });

interface DotProps {
  cx?: number;
  cy?: number;
}

const SbpDot = ({ cx, cy }: DotProps) =>
  cx === undefined || cy === undefined || Number.isNaN(cy) ? (
    <g />
  ) : (
    <circle cx={cx} cy={cy} r={3.5} className={styles.dotSbp} />
  );

const DbpDot = ({ cx, cy }: DotProps) =>
  cx === undefined || cy === undefined || Number.isNaN(cy) ? (
    <g />
  ) : (
    <rect
      x={cx - 3}
      y={cy - 3}
      width={6}
      height={6}
      transform={`rotate(45 ${cx} ${cy})`}
      className={styles.dotDbp}
    />
  );

interface TipProps {
  active?: boolean;
  payload?: readonly { payload?: ChartPoint }[];
  model: ChartModel;
}

/** Tooltip body. Rendered for hover, touch and keyboard (arrow keys on the focused chart). */
function ChartTooltip({ active, payload, model }: TipProps) {
  const p = active ? payload?.[0]?.payload : undefined;
  if (!p) return null;
  const alerts = model.alertsByDate.get(p.date) ?? [];
  return (
    <div className={styles.tip}>
      <p className={styles.tipTitle}>
        {formatDateMedium(p.date)}, {pl.slots[p.slot].toLowerCase()}
      </p>
      <p>
        {t.sessionAvg}:{' '}
        <strong>
          {nf.format(p.sbp)}/{nf.format(p.dbp)}
        </strong>{' '}
        {pl.today.unit} ({t.readingsN(p.readingCount)})
      </p>
      {p.rollingSbp !== null && p.rollingDbp !== null ? (
        <p>
          {t.rolling}: {nf.format(p.rollingSbp)}/{nf.format(p.rollingDbp)}
        </p>
      ) : null}
      {alerts.map((a) => (
        <p key={a.id} className={styles.tipAlert}>
          <span aria-hidden="true">{SEVERITY_GLYPH[a.severity]} </span>
          {t.alertMarker} ({SEVERITY_LABEL[a.severity]}): {a.explanation}
        </p>
      ))}
    </div>
  );
}

interface Props {
  model: ChartModel;
  thresholds: Settings['thresholds'];
}

/** Memoized: re-renders only when the model (memoized upstream) or thresholds change. */
const HistoryChart = memo(function HistoryChart({ model, thresholds: th }: Props) {
  const dense = model.points.length > 200;
  return (
    <div className={styles.chartBox}>
      <ResponsiveContainer width="100%" height={360}>
        <ComposedChart
          title={t.chartTitle}
          data={model.points}
          margin={{ top: 16, right: 12, bottom: 4, left: 0 }}
          accessibilityLayer
        >
          <CartesianGrid className={styles.grid} vertical={false} />
          <XAxis
            type="number"
            dataKey="x"
            domain={model.domainX}
            ticks={model.ticksX}
            tickFormatter={(x: number) => formatDateShort(tickDate(x))}
            className={styles.axis}
            allowDataOverflow
          />
          <YAxis
            type="number"
            domain={model.domainY}
            ticks={model.ticksY}
            className={styles.axis}
            width={40}
            unit=""
            allowDecimals={false}
          />
          <ReferenceArea
            y1={th.normalSystolicBelow}
            y2={th.elevatedSystolicFrom}
            fill="var(--status-elevated-bg)"
            fillOpacity={0.9}
            stroke="none"
            ifOverflow="hidden"
          />
          <ReferenceArea
            y1={th.normalDiastolicBelow}
            y2={th.elevatedDiastolicFrom}
            fill="var(--status-elevated-bg)"
            fillOpacity={0.9}
            stroke="none"
            ifOverflow="hidden"
          />
          {[
            th.normalSystolicBelow,
            th.elevatedSystolicFrom,
            th.normalDiastolicBelow,
            th.elevatedDiastolicFrom,
          ].map((y) => (
            <ReferenceLine
              key={y}
              y={y}
              stroke="var(--status-elevated)"
              strokeOpacity={0.9}
              strokeDasharray="4 4"
            />
          ))}
          <Line
            dataKey="rollingSbp"
            name={`${t.rolling}, SBP`}
            stroke="var(--chart-sbp)"
            strokeWidth={2.5}
            dot={false}
            activeDot={false}
            connectNulls
            isAnimationActive={false}
            legendType="none"
          />
          <Line
            dataKey="rollingDbp"
            name={`${t.rolling}, DBP`}
            stroke="var(--chart-dia)"
            strokeWidth={2.5}
            strokeDasharray="7 4"
            dot={false}
            activeDot={false}
            connectNulls
            isAnimationActive={false}
            legendType="none"
          />
          <Line
            dataKey="sbp"
            name={t.systolic}
            stroke="none"
            dot={dense ? { r: 2, className: styles.dotSbp } : SbpDot}
            activeDot={false}
            isAnimationActive={false}
            legendType="none"
          />
          <Line
            dataKey="dbp"
            name={t.diastolic}
            stroke="none"
            dot={dense ? { r: 2, className: styles.dotDbp } : DbpDot}
            activeDot={false}
            isAnimationActive={false}
            legendType="none"
          />
          {model.alertMarks.map((m) => (
            <ReferenceDot
              key={m.date}
              x={m.x}
              y={model.domainY[1] - 6}
              ifOverflow="visible"
              shape={({ cx, cy }: DotProps) => (
                <text
                  x={cx}
                  y={cy}
                  textAnchor="middle"
                  dominantBaseline="central"
                  className={styles.alertGlyph}
                >
                  {SEVERITY_GLYPH[m.severity]}
                </text>
              )}
            />
          ))}
          <Tooltip
            content={(p) => <ChartTooltip {...(p as Omit<TipProps, 'model'>)} model={model} />}
            isAnimationActive={false}
            cursor={{ className: styles.cursor }}
          />
        </ComposedChart>
      </ResponsiveContainer>
    </div>
  );
});

export default HistoryChart;
