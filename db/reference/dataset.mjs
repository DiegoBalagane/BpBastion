// Shared fixture definition for the T-SQL reference checks: the dataset (sessions, alerts) and plain-arithmetic helpers.
// Used by generate.mjs (writes 01_dataset.sql / 02_expected.sql) and verify_report.mjs (S07b report procedure).
// No dependencies.

export const USER_A = 'f1f1f1f1-0000-4000-8000-00000000000a';
export const USER_B = 'f1f1f1f1-0000-4000-8000-00000000000b'; // leakage guard: must never appear in user A results
export const M = 1; // Slot.Morning
export const E = 2; // Slot.Evening
export const N = null;

// [user, localDate, slot, [[systolic, diastolic, pulse], ...]] in insertion (Ordinal) order.
// User A: 10 days with data in 2026-11-02..13, gaps on 05, 11; a 3-reading session (11-04, no pulse);
// a single-slot day (11-04 morning only, 11-08 evening only); a 1-reading session (11-13 morning);
// a partially missing pulse (11-13 evening).
export const sessions = [
  [USER_A, '2026-11-02', M, [[150, 95, 80], [146, 93, 78]]],
  [USER_A, '2026-11-02', E, [[140, 90, 76], [138, 88, 74]]],
  [USER_A, '2026-11-03', M, [[134, 86, 72], [130, 84, 70]]],
  [USER_A, '2026-11-03', E, [[128, 82, 70], [126, 80, 68]]],
  [USER_A, '2026-11-04', M, [[132, 84, N], [128, 82, N], [130, 83, N]]],
  [USER_A, '2026-11-06', M, [[136, 88, 74], [132, 86, 72]]],
  [USER_A, '2026-11-06', E, [[124, 78, 66], [122, 76, 64]]],
  [USER_A, '2026-11-07', M, [[130, 82, 70], [128, 80, 70]]],
  [USER_A, '2026-11-07', E, [[126, 80, 68], [124, 78, 66]]],
  [USER_A, '2026-11-08', E, [[120, 76, 64], [118, 74, 62]]],
  [USER_A, '2026-11-09', M, [[138, 90, 76], [134, 88, 74]]],
  [USER_A, '2026-11-09', E, [[130, 84, 70], [128, 82, 68]]],
  [USER_A, '2026-11-10', M, [[126, 80, 68], [124, 78, 66]]],
  [USER_A, '2026-11-10', E, [[122, 76, 64], [120, 74, 62]]],
  [USER_A, '2026-11-12', M, [[140, 90, 78], [136, 88, 76]]],
  [USER_A, '2026-11-12', E, [[132, 84, 72], [130, 82, 70]]],
  [USER_A, '2026-11-13', M, [[128, 80, 70]]],
  [USER_A, '2026-11-13', E, [[124, 78, N], [126, 80, 68]]],
  [USER_B, '2026-11-03', M, [[180, 100, 90], [178, 98, 88]]],
  [USER_B, '2026-11-04', E, [[170, 95, 85], [168, 93, 83]]],
];

// ---------- arithmetic helpers ----------
export const mean = (xs) => (xs.length ? xs.reduce((a, b) => a + b, 0) / xs.length : null);
export const sampleSd = (xs) => {
  if (xs.length < 2) return null;
  const m = mean(xs);
  return Math.sqrt(xs.reduce((a, x) => a + (x - m) ** 2, 0) / (xs.length - 1));
};
export const percentileCont = (xs, p) => {
  if (!xs.length) return null;
  const s = [...xs].sort((a, b) => a - b);
  const rn = p * (s.length - 1);
  const lo = Math.floor(rn), hi = Math.ceil(rn);
  return s[lo] + (rn - lo) * (s[hi] - s[lo]);
};
export const addDays = (iso, n) => {
  const d = new Date(`${iso}T00:00:00Z`);
  d.setUTCDate(d.getUTCDate() + n);
  return d.toISOString().slice(0, 10);
};
export const dayDiff = (a, b) => (Date.parse(`${b}T00:00:00Z`) - Date.parse(`${a}T00:00:00Z`)) / 86400000;
export const sql = (v) => (v === null || v === undefined ? 'NULL' : typeof v === 'string' ? `'${v}'` : Number(v.toFixed(6)).toString());
export const values = (rows) => rows.map((r) => `    (${r.map(sql).join(', ')})`).join(',\n');

export const readingsOf = (user) =>
  sessions.filter((s) => s[0] === user).flatMap(([, date, slot, rs]) =>
    rs.map(([sys, dia, pulse], i) => ({ date, slot, ordinal: i + 1, sys, dia, pulse })));
export const pulses = (rs) => rs.map((r) => r.pulse).filter((p) => p !== null);

// Alerts of the fixture users (bp.Alert), for bp.usp_GetDoctorReportData (S07b).
// [n, user, detector, type, severity, status(1 open, 2 acknowledged, 3 superseded), windowFrom, windowTo, occurredAtUtc, explanation]
export const alerts = [
  [1, USER_A, 'critical-threshold', 1, 3, 1, '2026-11-03', '2026-11-03', '2026-11-03 06:00:00', 'Alert A1 critical'],
  [2, USER_A, 'elevated-streak', 2, 2, 2, '2026-11-02', '2026-11-04', '2026-11-04 07:30:00', 'Alert A2 streak acknowledged'],
  [3, USER_A, 'jump-vs-baseline', 3, 2, 3, '2026-11-06', '2026-11-06', '2026-11-06 07:00:00', 'Alert A3 superseded (never reported)'],
  [4, USER_A, 'jump-vs-baseline', 3, 1, 1, '2026-10-30', '2026-11-02', '2026-11-02 06:00:00', 'Alert A4 overlaps the range start'],
  [5, USER_A, 'elevated-streak', 2, 2, 1, '2026-11-13', '2026-11-14', '2026-11-14 07:00:00', 'Alert A5 overlaps the range end'],
  [6, USER_A, 'jump-vs-baseline', 3, 1, 1, '2026-11-14', '2026-11-15', '2026-11-15 07:00:00', 'Alert A6 outside the range'],
  [7, USER_B, 'critical-threshold', 1, 3, 1, '2026-11-03', '2026-11-03', '2026-11-03 06:00:00', 'Alert B1 other user'],
];
