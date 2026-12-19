// Generates the T-SQL reference fixture (01_dataset.sql) and the expected values (02_expected.sql).
// The expected values are computed here with plain arithmetic, independently of the T-SQL objects under test
// (spec 5.7: "results computed by hand or in a separate reference script"). Semantics follow ADR 0011.
// Usage: node db/reference/generate.mjs   (no dependencies; rewrites the two .sql files next to this script)

import { writeFileSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';

const here = dirname(fileURLToPath(import.meta.url));
const USER_A = 'f1f1f1f1-0000-4000-8000-00000000000a';
const USER_B = 'f1f1f1f1-0000-4000-8000-00000000000b'; // leakage guard: must never appear in user A results
const M = 1; // Slot.Morning
const E = 2; // Slot.Evening
const N = null;

// [user, localDate, slot, [[systolic, diastolic, pulse], ...]] in insertion (Ordinal) order.
// User A: 10 days with data in 2026-11-02..13, gaps on 05, 11; a 3-reading session (11-04, no pulse);
// a single-slot day (11-04 morning only, 11-08 evening only); a 1-reading session (11-13 morning);
// a partially missing pulse (11-13 evening).
const sessions = [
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
const mean = (xs) => (xs.length ? xs.reduce((a, b) => a + b, 0) / xs.length : null);
const sampleSd = (xs) => {
  if (xs.length < 2) return null;
  const m = mean(xs);
  return Math.sqrt(xs.reduce((a, x) => a + (x - m) ** 2, 0) / (xs.length - 1));
};
const percentileCont = (xs, p) => {
  if (!xs.length) return null;
  const s = [...xs].sort((a, b) => a - b);
  const rn = p * (s.length - 1);
  const lo = Math.floor(rn), hi = Math.ceil(rn);
  return s[lo] + (rn - lo) * (s[hi] - s[lo]);
};
const addDays = (iso, n) => {
  const d = new Date(`${iso}T00:00:00Z`);
  d.setUTCDate(d.getUTCDate() + n);
  return d.toISOString().slice(0, 10);
};
const dayDiff = (a, b) => (Date.parse(`${b}T00:00:00Z`) - Date.parse(`${a}T00:00:00Z`)) / 86400000;
const sql = (v) => (v === null || v === undefined ? 'NULL' : typeof v === 'string' ? `'${v}'` : Number(v.toFixed(6)).toString());
const values = (rows) => rows.map((r) => `    (${r.map(sql).join(', ')})`).join(',\n');

const readingsOf = (user) =>
  sessions.filter((s) => s[0] === user).flatMap(([, date, slot, rs]) =>
    rs.map(([sys, dia, pulse], i) => ({ date, slot, ordinal: i + 1, sys, dia, pulse })));
const pulses = (rs) => rs.map((r) => r.pulse).filter((p) => p !== null);

// ---------- expected: vw_SessionAverage ----------
const expSession = sessions.filter((s) => s[0] === USER_A).map(([, date, slot, rs]) => {
  const sys = mean(rs.map((r) => r[0])), dia = mean(rs.map((r) => r[1]));
  const p = rs.map((r) => r[2]).filter((x) => x !== null);
  return [date, slot, rs.length, sys, dia, p.length ? mean(p) : null, sys - dia];
});

// ---------- expected: vw_DailyStats ----------
const dates = [...new Set(readingsOf(USER_A).map((r) => r.date))].sort();
const daily = dates.map((date) => {
  const rs = readingsOf(USER_A).filter((r) => r.date === date);
  const m = rs.filter((r) => r.slot === M), e = rs.filter((r) => r.slot === E);
  const sys = mean(rs.map((r) => r.sys)), dia = mean(rs.map((r) => r.dia));
  const ms = mean(m.map((r) => r.sys)), md = mean(m.map((r) => r.dia));
  const es = mean(e.map((r) => r.sys)), ed = mean(e.map((r) => r.dia));
  return {
    date, sys, dia,
    row: [date, rs.length, new Set(rs.map((r) => r.slot)).size, sys, dia, mean(pulses(rs)), sys - dia,
      ms, md, es, ed, ms !== null && es !== null ? ms - es : null, md !== null && ed !== null ? md - ed : null],
  };
});

// ---------- expected: vw_Rolling (last 7 days WITH DATA, mean of daily means) ----------
const expRolling = daily.map((d, i) => {
  const frame = daily.slice(Math.max(0, i - 6), i + 1);
  const s = frame.map((f) => f.sys), di = frame.map((f) => f.dia);
  return [d.date, frame.length, dayDiff(frame[0].date, d.date) + 1, mean(s), mean(di), sampleSd(s), sampleSd(di)];
});

// ---------- expected: fn_ProtocolWindow ----------
const protocolCase = (user, from) => {
  const to = addDays(from, 6);
  const rs = readingsOf(user).filter((r) => r.date >= from && r.date <= to);
  const days = [...new Set(rs.map((r) => r.date))].sort();
  const excluded = days[0] ?? null;
  const inc = rs.filter((r) => r.date !== excluded);
  const protocol = rs.filter((r) => r.ordinal <= 2).length;
  const sys = mean(inc.map((r) => r.sys)), dia = mean(inc.map((r) => r.dia));
  const cls = sys === null ? null : sys >= 135 || dia >= 85 ? 'Elevated' : sys < 130 && dia < 80 ? 'Normal' : 'Borderline';
  return [user, from, to, excluded, days.length, rs.length, inc.length, protocol, protocol / 28,
    inc.length < 12 ? 1 : 0, sys, dia, mean(pulses(inc)), sys === null ? null : sys - dia, cls];
};
const expProtocol = [
  protocolCase(USER_A, '2026-11-02'), // first calendar day has data -> 11-02 excluded
  protocolCase(USER_A, '2026-11-05'), // 11-05 empty -> first day WITH DATA (11-06) excluded
  protocolCase(USER_A, '2026-11-13'), // only 11-13 in window -> everything excluded, averages NULL
  protocolCase(USER_A, '2026-10-01'), // no data at all
  protocolCase(USER_B, '2026-11-02'), // other user, isolation
];

// ---------- expected: fn_VariabilityIndices ----------
const variabilityCase = (from, to) => {
  const ds = daily.filter((d) => d.date >= from && d.date <= to);
  const ok = ds.length >= 6;
  const arv = (k) => mean(ds.slice(1).map((d, i) => Math.abs(d[k] - ds[i][k])));
  const s = ds.map((d) => d.sys), di = ds.map((d) => d.dia);
  return [from, to, ds.length, ok ? 'Ok' : 'InsufficientData',
    ok ? sampleSd(s) : null, ok ? (sampleSd(s) / mean(s)) * 100 : null, ok ? arv('sys') : null,
    ok ? sampleSd(di) : null, ok ? (sampleSd(di) / mean(di)) * 100 : null, ok ? arv('dia') : null];
};
const expVariability = [
  variabilityCase('2026-11-02', '2026-11-13'), // 10 days
  variabilityCase('2026-11-02', '2026-11-08'), // exactly 6 days -> gate passes (BR-8 boundary)
  variabilityCase('2026-11-02', '2026-11-07'), // 5 days -> InsufficientData, no numbers
];

// ---------- expected: fn_Percentiles (session values) ----------
const percentileCase = (from, to) => {
  const ss = expSession.filter((s) => s[0] >= from && s[0] <= to);
  const s = ss.map((x) => x[3]), d = ss.map((x) => x[4]);
  return [from, to, ss.length, percentileCont(s, 0.1), percentileCont(s, 0.5), percentileCont(s, 0.9),
    percentileCont(d, 0.1), percentileCont(d, 0.5), percentileCont(d, 0.9)];
};
const expPercentiles = [
  percentileCase('2026-11-02', '2026-11-13'),
  percentileCase('2026-11-13', '2026-11-13'),
  percentileCase('2026-12-01', '2026-12-31'),
];

// ---------- 01_dataset.sql ----------
const hex12 = (n) => n.toString().padStart(12, '0');
const days = [...new Set(sessions.map((s) => `${s[0]}|${s[1]}`))];
let readingNo = 0;
const datasetRows = sessions.flatMap(([user, date, slot, rs], si) => rs.map(([sys, dia, pulse], i) => {
  readingNo += 1;
  return [user, date, slot, i + 1, sys, dia, pulse,
    `00000001-0000-0000-0000-${hex12(days.indexOf(`${user}|${date}`) + 1)}`,
    `00000002-0000-0000-0000-${hex12(si + 1)}`,
    `00000003-0000-0000-0000-${hex12(readingNo)}`];
}));

const header = (title) => `-- ${title}\n-- GENERATED by db/reference/generate.mjs - do not edit by hand; edit the generator and re-run it.\n`;

writeFileSync(join(here, '01_dataset.sql'), `${header('Reference fixture for the S04a T-SQL objects (ADR 0011). Re-runnable: removes the fixture users first.')}
SET NOCOUNT ON;
SET XACT_ABORT ON;

BEGIN TRANSACTION;

DELETE FROM bp.MeasurementDay
WHERE UserId IN ('${USER_A}', '${USER_B}');

DECLARE @Fixture TABLE (
    UserId uniqueidentifier NOT NULL, LocalDate date NOT NULL, Slot tinyint NOT NULL, Ordinal int NOT NULL,
    Systolic int NOT NULL, Diastolic int NOT NULL, Pulse int NULL,
    DayId uniqueidentifier NOT NULL, SessionId uniqueidentifier NOT NULL, ReadingId uniqueidentifier NOT NULL);

INSERT INTO @Fixture (UserId, LocalDate, Slot, Ordinal, Systolic, Diastolic, Pulse, DayId, SessionId, ReadingId)
VALUES
${values(datasetRows)};

INSERT INTO bp.MeasurementDay (Id, UserId, LocalDate)
SELECT DISTINCT DayId, UserId, LocalDate FROM @Fixture;

INSERT INTO bp.Session (Id, DayId, Slot)
SELECT DISTINCT SessionId, DayId, Slot FROM @Fixture;

-- Local slot time 07:00 / 20:00 in Europe/Warsaw (UTC+1 in November) plus one minute per reading.
INSERT INTO bp.Reading (Id, SessionId, Systolic, Diastolic, Pulse, MeasuredAtUtc, Ordinal, IsBackfilled, Note)
SELECT ReadingId, SessionId, Systolic, Diastolic, Pulse,
       DATEADD(minute, Ordinal - 1, DATEADD(hour, CASE Slot WHEN 1 THEN 6 ELSE 19 END, CAST(LocalDate AS datetime2(3)))),
       Ordinal, 0, NULL
FROM @Fixture;

COMMIT TRANSACTION;

DECLARE @Loaded int = (SELECT COUNT(*) FROM @Fixture);
PRINT CONCAT('Fixture loaded: ', @Loaded, ' readings.');
`);

// ---------- 02_expected.sql ----------
writeFileSync(join(here, '02_expected.sql'), `${header('Expected values for 03_compare.sql, computed in JavaScript, independently of the T-SQL objects.')}-- Temp tables: run 01, 02 and 03 on the same connection.
SET NOCOUNT ON;

DROP TABLE IF EXISTS #ExpSessionAverage, #ExpDailyStats, #ExpRolling, #ExpProtocolWindow, #ExpVariability, #ExpPercentiles;

CREATE TABLE #ExpSessionAverage (LocalDate date, Slot tinyint, ReadingCount int, Systolic float, Diastolic float, Pulse float, PulsePressure float);
INSERT INTO #ExpSessionAverage VALUES
${values(expSession)};

CREATE TABLE #ExpDailyStats (LocalDate date, ReadingCount int, SessionCount int, Systolic float, Diastolic float, Pulse float,
    PulsePressure float, MorningSystolic float, MorningDiastolic float, EveningSystolic float, EveningDiastolic float,
    MorningEveningSystolicDiff float, MorningEveningDiastolicDiff float);
INSERT INTO #ExpDailyStats VALUES
${values(daily.map((d) => d.row))};

CREATE TABLE #ExpRolling (LocalDate date, RollingDayCount int, RollingSpanDays int, RollingSystolic float, RollingDiastolic float,
    RollingSystolicSd float, RollingDiastolicSd float);
INSERT INTO #ExpRolling VALUES
${values(expRolling)};

CREATE TABLE #ExpProtocolWindow (UserId uniqueidentifier, WindowStart date, WindowEnd date, ExcludedDate date, DaysWithData int,
    ReadingCount int, IncludedReadingCount int, ProtocolReadingCount int, Completeness float, IsPreliminary bit,
    Systolic float, Diastolic float, Pulse float, PulsePressure float, Classification varchar(16));
INSERT INTO #ExpProtocolWindow VALUES
${values(expProtocol)};

CREATE TABLE #ExpVariability (FromDate date, ToDate date, DayCount int, Status varchar(16), SystolicSd float, SystolicCv float,
    SystolicArv float, DiastolicSd float, DiastolicCv float, DiastolicArv float);
INSERT INTO #ExpVariability VALUES
${values(expVariability)};

CREATE TABLE #ExpPercentiles (FromDate date, ToDate date, SessionCount int, SystolicP10 float, SystolicP50 float, SystolicP90 float,
    DiastolicP10 float, DiastolicP50 float, DiastolicP90 float);
INSERT INTO #ExpPercentiles VALUES
${values(expPercentiles)};

PRINT 'Expected values loaded.';
`);

console.log('Wrote 01_dataset.sql and 02_expected.sql');
