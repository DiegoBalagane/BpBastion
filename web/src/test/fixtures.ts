import { addDays, todayIn } from '../lib/dates';
import type {
  AlertView,
  DayView,
  HistoryView,
  ReportView,
  Settings,
  StatsSummary,
  Variability,
} from '../api/queries';
import { CONSENT_VERSION } from '../lib/consent';

export const ZONE = 'Europe/Warsaw';
export const today = () => todayIn(ZONE);

export const settings = (over: Partial<Settings> = {}): Settings => ({
  timeZoneId: ZONE,
  morningSlotTime: '07:00:00',
  eveningSlotTime: '20:00:00',
  graceMinutes: 120,
  thresholds: {
    normalSystolicBelow: 130,
    normalDiastolicBelow: 80,
    elevatedSystolicFrom: 135,
    elevatedDiastolicFrom: 85,
    criticalSystolicFrom: 180,
    criticalDiastolicFrom: 110,
  },
  reminderOptOut: false,
  displayName: 'Anna',
  email: 'anna@example.test',
  pendingEmail: null,
  ...over,
});

type Reading = DayView['slots'][number]['readings'][number];
export const reading = (systolic: number, diastolic: number, id = `r-${systolic}-${diastolic}`): Reading => ({
  id,
  systolic,
  diastolic,
  pulse: null,
  note: null,
  measuredAtUtc: new Date().toISOString(),
  isBackfilled: false,
});

export const slot = (
  name: 'morning' | 'evening',
  status: 'missing' | 'done' | 'overdue',
  readings: Reading[] = [],
): DayView['slots'][number] => ({
  slot: name,
  status,
  slotTime: name === 'morning' ? '07:00:00' : '20:00:00',
  overdueAfter: name === 'morning' ? '09:00:00' : '22:00:00',
  average: null,
  readings,
});

export const day = (slots: DayView['slots']): DayView => ({ date: today(), timeZone: ZONE, slots });

export const emptyDay = () => day([slot('morning', 'missing'), slot('evening', 'missing')]);

export const problem = (status: number, code?: string) =>
  ({ type: 'about:blank', title: 'x', status, ...(code ? { code } : {}) }) as const;

export const history = (days = 3): HistoryView => {
  const dates = Array.from({ length: days }, (_, i) => addDays(today(), i - days + 1));
  return {
    from: dates[0] ?? today(),
    to: today(),
    sessions: dates.flatMap((date) =>
      (['morning', 'evening'] as const).map((s) => ({
        date,
        slot: s,
        readingCount: 2,
        systolic: s === 'morning' ? 128 : 142,
        diastolic: s === 'morning' ? 79 : 91,
        pulse: 70,
        pulsePressure: 49,
      })),
    ),
    days: dates.map((date) => ({
      date,
      systolic: 135,
      diastolic: 85,
      rollingDayCount: 3,
      rollingSpanDays: 3,
      rollingSystolic: 134,
      rollingDiastolic: 84,
    })),
  };
};

export const home = (over: Partial<StatsSummary['last7Days']> = {}): StatsSummary['last7Days'] => ({
  windowStart: addDays(today(), -6),
  windowEnd: today(),
  excludedDate: null,
  daysWithData: 7,
  readingCount: 28,
  includedReadingCount: 24,
  completeness: 1,
  isPreliminary: false,
  systolic: 131.4,
  diastolic: 82.1,
  pulse: 70,
  pulsePressure: 49,
  classification: 'borderline',
  ...over,
});

export const summary = (over: Partial<StatsSummary> = {}): StatsSummary => ({
  from: addDays(today(), -29),
  to: today(),
  range: {
    daysWithData: 3,
    sessionCount: 6,
    readingCount: 12,
    systolic: 135,
    diastolic: 85,
    pulse: 70,
    pulsePressure: 50,
    daysWithBothSlots: 3,
    morningEveningSystolicDiff: -4,
    morningEveningDiastolicDiff: -2,
  },
  last7Days: home(),
  last30Days: home(),
  classes: { normal: 1, borderline: 1, elevated: 1 },
  percentiles: {
    sessionCount: 6,
    systolic: { p10: 120, p50: 135, p90: 150 },
    diastolic: { p10: 75, p50: 85, p90: 95 },
  },
  ...over,
});

export const variability = (over: Partial<Variability> = {}): Variability => ({
  from: addDays(today(), -29),
  to: today(),
  status: 'ok',
  daysWithData: 20,
  minimumDays: 7,
  missingDays: 10,
  systolic: { sd: 8.1, cv: 6.2, arv: 7.5 },
  diastolic: { sd: 5.1, cv: 6.0, arv: 4.5 },
  ...over,
});

export const alert = (over: Partial<AlertView> = {}): AlertView => ({
  id: 'a1',
  detectorId: 'critical-threshold',
  type: 'criticalReading',
  severity: 'critical',
  status: 'open',
  windowFrom: today(),
  windowTo: today(),
  occurredAtUtc: new Date().toISOString(),
  createdAtUtc: new Date().toISOString(),
  acknowledgedAtUtc: null,
  explanation: 'Zapisany pomiar jest bardzo wysoki.',
  evidence: { systolic: 190 },
  ...over,
});

export const report = (over: Partial<ReportView> = {}): ReportView => ({
  id: 'rep-1',
  status: 'requested',
  from: addDays(today(), -29),
  to: today(),
  requestedAtUtc: new Date().toISOString(),
  updatedAtUtc: new Date().toISOString(),
  completedAtUtc: null,
  failedAtUtc: null,
  failureCode: null,
  failedStep: null,
  downloadUrl: null,
  ...over,
});

export const mfaStatus = (over: Record<string, unknown> = {}) => ({
  enabled: false,
  required: false,
  sessionVerified: false,
  recoveryCodesLeft: 0,
  ...over,
});

export const consent = (over: Record<string, unknown> = {}) => ({
  currentVersion: CONSENT_VERSION,
  granted: true,
  grantedVersion: CONSENT_VERSION,
  grantedAt: new Date().toISOString(),
  ...over,
});
