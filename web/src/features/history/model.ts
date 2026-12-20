import type { AlertView, HistoryView, Slot } from '../../api/queries';
import { fromDayNumber, toDayNumber } from '../../lib/dates';

export interface ChartPoint {
  /** Day number + 0.25 (morning) / 0.75 (evening): one x position per session, ordered in time. */
  x: number;
  date: string;
  slot: Slot;
  readingCount: number;
  sbp: number;
  dbp: number;
  rollingSbp: number | null;
  rollingDbp: number | null;
  rollingDays: number;
}

export interface AlertMark {
  date: string;
  x: number;
  severity: AlertView['severity'];
  count: number;
}

export interface ChartModel {
  points: ChartPoint[];
  alertMarks: AlertMark[];
  alertsByDate: Map<string, AlertView[]>;
  domainX: [number, number];
  domainY: [number, number];
  ticksX: number[];
  ticksY: number[];
}

const SEVERITY_RANK = { info: 0, warning: 1, critical: 2 } as const;

/** Alerts that still stand (not superseded) and end inside the range, grouped by their last window day. */
export function groupAlerts(alerts: readonly AlertView[] | undefined, from: string, to: string) {
  const byDate = new Map<string, AlertView[]>();
  for (const a of alerts ?? []) {
    if (a.status === 'superseded') continue;
    const date = a.windowTo.slice(0, 10);
    if (date < from || date > to) continue;
    const list = byDate.get(date);
    if (list) list.push(a);
    else byDate.set(date, [a]);
  }
  return byDate;
}

const roundDown = (n: number) => Math.floor(n / 20) * 20;
const roundUp = (n: number) => Math.ceil(n / 20) * 20;

/**
 * Pure transform of API data into chart series. Called inside `useMemo`, so it only runs when the data or
 * thresholds change, never on tooltip hovers or unrelated state updates.
 */
export function buildChartModel(
  history: HistoryView,
  alertsByDate: Map<string, AlertView[]>,
  from: string,
  to: string,
  bandValues: readonly number[],
): ChartModel {
  const rolling = new Map(history.days.map((d) => [d.date, d] as const));
  const points: ChartPoint[] = history.sessions.map((s) => {
    const day = rolling.get(s.date);
    return {
      x: toDayNumber(s.date) + (s.slot === 'morning' ? 0.25 : 0.75),
      date: s.date,
      slot: s.slot,
      readingCount: s.readingCount,
      sbp: s.systolic,
      dbp: s.diastolic,
      rollingSbp: day ? day.rollingSystolic : null,
      rollingDbp: day ? day.rollingDiastolic : null,
      rollingDays: day?.rollingDayCount ?? 0,
    };
  });
  points.sort((a, b) => a.x - b.x);

  let lo = Math.min(...bandValues);
  let hi = Math.max(...bandValues);
  for (const p of points) {
    lo = Math.min(lo, p.dbp);
    hi = Math.max(hi, p.sbp);
  }
  const domainY: [number, number] = [Math.max(0, roundDown(lo - 10)), roundUp(hi + 15)];
  const ticksY: number[] = [];
  for (let y = domainY[0]; y <= domainY[1]; y += 20) ticksY.push(y);

  const fromN = toDayNumber(from);
  const toN = toDayNumber(to) + 1;
  const span = toN - fromN;
  const step = Math.max(1, Math.ceil(span / 6));
  const ticksX: number[] = [];
  for (let n = fromN; n < toN; n += step) ticksX.push(n);

  const alertMarks: AlertMark[] = [];
  for (const [date, list] of alertsByDate) {
    const severity = list.reduce<AlertView['severity']>(
      (best, a) => (SEVERITY_RANK[a.severity] > SEVERITY_RANK[best] ? a.severity : best),
      'info',
    );
    alertMarks.push({ date, x: toDayNumber(date) + 0.5, severity, count: list.length });
  }

  return { points, alertMarks, alertsByDate, domainX: [fromN, toN], domainY, ticksX, ticksY };
}

export const tickDate = (x: number) => fromDayNumber(Math.floor(x));
