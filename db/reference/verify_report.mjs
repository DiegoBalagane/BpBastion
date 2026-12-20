// Reference check of bp.usp_GetDoctorReportData (S07b, ADR 0023): runs 01_dataset.sql and 04_report_call.sql in the
// SQL Server container, parses the result sets and compares them with values computed here in plain JavaScript,
// independently of the T-SQL. Prints PASS/FAIL per case and exits non-zero on any mismatch.
// Usage: node db/reference/verify_report.mjs [database=BpBastion] [container=bpbastion-mssql-1]
// The SA password is read from deploy/.env (never printed). Run only against a migrated NON-production database.
import { readFileSync } from 'node:fs';
import { spawnSync } from 'node:child_process';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { USER_A, USER_B, M, E, sessions, alerts, mean, sampleSd, addDays, readingsOf, pulses } from './dataset.mjs';

const here = dirname(fileURLToPath(import.meta.url));
const database = process.argv[2] ?? 'BpBastion';
const container = process.argv[3] ?? 'bpbastion-mssql-1';
const password = /^MSSQL_SA_PASSWORD=(.*)$/m.exec(readFileSync(join(here, '..', '..', 'deploy', '.env'), 'utf8'))?.[1]?.trim();
if (!password) throw new Error('MSSQL_SA_PASSWORD not found in deploy/.env');

// ---------- run the SQL ----------
const sqlText = ['01_dataset.sql', '04_report_call.sql'].map((f) => readFileSync(join(here, f), 'utf8')).join('\nGO\n');
const run = spawnSync('docker', ['exec', '-i', '-e', `SQLCMDPASSWORD=${password}`, container, '/opt/mssql-tools18/bin/sqlcmd',
  '-S', 'localhost', '-U', 'sa', '-C', '-I', '-b', '-d', database, '-s', '|', '-y', '0'], { input: sqlText, encoding: 'utf8', maxBuffer: 64 * 1024 * 1024 });
if (run.status !== 0) { console.error(run.stdout, run.stderr); throw new Error('sqlcmd failed'); }

// ---------- parse: sqlcmd prints no headers here; result sets are told apart by their column count ----------
const SHAPES = {
  19: ['summary', ['RangeFrom', 'RangeTo', 'DaysInRange', 'DaysWithData', 'SessionCount', 'ReadingCount', 'ExcludedDate', 'IncludedReadingCount',
    'IsPreliminary', 'Completeness', 'Systolic', 'Diastolic', 'Pulse', 'PulsePressure', 'Classification', 'NormalSystolicBelow',
    'NormalDiastolicBelow', 'ElevatedSystolicFrom', 'ElevatedDiastolicFrom']],
  13: ['daily', ['LocalDate', 'ReadingCount', 'SessionCount', 'Systolic', 'Diastolic', 'Pulse', 'PulsePressure', 'MorningSystolic',
    'MorningDiastolic', 'EveningSystolic', 'EveningDiastolic', 'IsExcluded', 'Classification']],
  3: ['classes', ['Normal', 'Borderline', 'Elevated']],
  7: ['alerts', ['OccurredAtUtc', 'DetectorId', 'Severity', 'Status', 'WindowFrom', 'WindowTo', 'Explanation']],
  9: ['variability', ['DayCount', 'MinimumDays', 'Status', 'SystolicSd', 'SystolicCv', 'SystolicArv', 'DiastolicSd', 'DiastolicCv', 'DiastolicArv']],
};
const cases = {};
let current = null;
for (const raw of run.stdout.split(/\r?\n/)) {
  const line = raw.trimEnd();
  if (line.startsWith('##CASE ')) { current = line.slice(7); cases[current] = { summary: [], daily: [], classes: [], alerts: [], variability: [] }; continue; }
  if (current === null || line === '' || /^\(\d+ rows? affected\)$/.test(line) || line.startsWith('Changed database')) continue;
  const cells = line.split('|').map((v) => v.trim());
  const shape = SHAPES[cells.length];
  if (!shape) throw new Error(`Unexpected row with ${cells.length} columns in case ${current}`);
  cases[current][shape[0]].push(Object.fromEntries(cells.map((v, i) => [shape[1][i], v === 'NULL' ? null : v])));
}

// ---------- expectations (plain arithmetic) ----------
const classify = (sys, dia) => (sys >= 135 || dia >= 85 ? 'Elevated' : sys < 130 && dia < 80 ? 'Normal' : 'Borderline');
const expected = (user, from, to) => {
  const rs = readingsOf(user).filter((r) => r.date >= from && r.date <= to);
  const days = [...new Set(rs.map((r) => r.date))].sort();
  const excluded = days[0] ?? null;
  const inc = rs.filter((r) => r.date !== excluded);
  const protocol = rs.filter((r) => r.ordinal <= 2).length;
  const span = (Date.parse(`${to}T00:00:00Z`) - Date.parse(`${from}T00:00:00Z`)) / 86400000 + 1;
  const sys = mean(inc.map((r) => r.sys)), dia = mean(inc.map((r) => r.dia));
  const sessionKeys = new Set(rs.map((r) => `${r.date}|${r.slot}`));
  const daily = days.map((d, i) => {
    const day = rs.filter((r) => r.date === d);
    const m = day.filter((r) => r.slot === M), e = day.filter((r) => r.slot === E);
    const ds = mean(day.map((r) => r.sys)), dd = mean(day.map((r) => r.dia));
    return { LocalDate: d, ReadingCount: day.length, SessionCount: new Set(day.map((r) => r.slot)).size,
      Systolic: ds, Diastolic: dd, Pulse: mean(pulses(day)), PulsePressure: ds - dd,
      MorningSystolic: mean(m.map((r) => r.sys)), MorningDiastolic: mean(m.map((r) => r.dia)),
      EveningSystolic: mean(e.map((r) => r.sys)), EveningDiastolic: mean(e.map((r) => r.dia)),
      IsExcluded: i === 0 ? 1 : 0, Classification: classify(ds, dd) };
  });
  const sd = (k) => sampleSd(daily.map((d) => d[k])), mn = (k) => mean(daily.map((d) => d[k]));
  const arv = (k) => mean(daily.slice(1).map((d, i) => Math.abs(d[k] - daily[i][k])));
  const ok = daily.length >= 6;
  return {
    summary: { RangeFrom: from, RangeTo: to, DaysInRange: span, DaysWithData: days.length, SessionCount: sessionKeys.size,
      ReadingCount: rs.length, ExcludedDate: excluded, IncludedReadingCount: inc.length, IsPreliminary: inc.length < 12 ? 1 : 0,
      Completeness: protocol / (4 * span), Systolic: sys, Diastolic: dia, Pulse: mean(pulses(inc)),
      PulsePressure: sys === null ? null : sys - dia, Classification: sys === null ? null : classify(sys, dia),
      NormalSystolicBelow: 130, NormalDiastolicBelow: 80, ElevatedSystolicFrom: 135, ElevatedDiastolicFrom: 85 },
    daily,
    classes: { Normal: daily.filter((d) => d.Classification === 'Normal').length,
      Borderline: daily.filter((d) => d.Classification === 'Borderline').length,
      Elevated: daily.filter((d) => d.Classification === 'Elevated').length },
    alerts: alerts.filter((a) => a[1] === user && a[5] !== 3 && a[7] >= from && a[6] <= to)
      .sort((a, b) => a[8].localeCompare(b[8]) || a[0] - b[0])
      .map((a) => ({ DetectorId: a[2], Severity: a[4], Status: a[5], WindowFrom: a[6], WindowTo: a[7], Explanation: a[9] })),
    variability: { DayCount: daily.length, MinimumDays: 6, Status: ok ? 'Ok' : 'InsufficientData',
      SystolicSd: ok ? sd('Systolic') : null, SystolicCv: ok ? (sd('Systolic') / mn('Systolic')) * 100 : null, SystolicArv: ok ? arv('Systolic') : null,
      DiastolicSd: ok ? sd('Diastolic') : null, DiastolicCv: ok ? (sd('Diastolic') / mn('Diastolic')) * 100 : null, DiastolicArv: ok ? arv('Diastolic') : null },
  };
};

const defs = {
  R1: [USER_A, '2026-11-02', '2026-11-13'], // full range, variability Ok, boundary-overlapping alerts, superseded hidden
  R2: [USER_A, '2026-11-02', '2026-11-04'], // short range -> preliminary ("wstepne"), variability InsufficientData
  R3: [USER_A, '2026-11-05', '2026-11-05'], // no data at all -> NULL averages, empty daily/alerts
  R4: [USER_B, '2026-11-02', '2026-11-13'], // other user: only their own data and alert
  R5: [USER_A, '2026-11-02', '2026-11-09'], // 21 included readings -> not preliminary
};

// ---------- compare ----------
const TOL = 1e-4;
const same = (exp, act) => {
  if (exp === null || exp === undefined) return act === null || act === undefined;
  if (act === null || act === undefined) return false;
  if (typeof exp === 'number') return Math.abs(exp - Number(act)) <= TOL;
  return String(exp) === String(act);
};
const diff = (label, exp, act) => Object.keys(exp).filter((k) => !same(exp[k], act?.[k]))
  .map((k) => `${label}.${k}: expected ${exp[k]}, got ${act?.[k]}`);

let failed = 0;
for (const [name, [user, from, to]] of Object.entries(defs)) {
  const exp = expected(user, from, to);
  const got = cases[name];
  const problems = [];
  if (!got) problems.push('no output for the case');
  else {
    if (got.summary.length !== 1) problems.push(`summary: expected 1 row, got ${got.summary.length}`);
    else problems.push(...diff('summary', exp.summary, got.summary[0]));
    if (got.daily.length !== exp.daily.length) problems.push(`daily: expected ${exp.daily.length} rows, got ${got.daily.length}`);
    else exp.daily.forEach((d, i) => problems.push(...diff(`daily[${d.LocalDate}]`, d, got.daily[i])));
    problems.push(...diff('classes', exp.classes, got.classes[0]));
    if (got.alerts.length !== exp.alerts.length) problems.push(`alerts: expected ${exp.alerts.length} rows, got ${got.alerts.length}`);
    else exp.alerts.forEach((a, i) => problems.push(...diff(`alerts[${i}]`, a, got.alerts[i])));
    problems.push(...diff('variability', exp.variability, got.variability[0]));
  }
  const cases_ = 1 + exp.daily.length + 1 + exp.alerts.length + 1;
  console.log(`${problems.length === 0 ? 'PASS' : 'FAIL'}  ${name}  ${user === USER_A ? 'A' : 'B'} ${from}..${to}  (${cases_} checked rows)`);
  problems.forEach((p) => console.log(`      ${p}`));
  if (problems.length) failed += 1;
}

// R6: an inverted range must THROW 50010 (sqlcmd -b exits non-zero and prints the error).
const bad = spawnSync('docker', ['exec', '-i', '-e', `SQLCMDPASSWORD=${password}`, container, '/opt/mssql-tools18/bin/sqlcmd',
  '-S', 'localhost', '-U', 'sa', '-C', '-I', '-b', '-d', database],
{ input: `EXEC bp.usp_GetDoctorReportData @UserId = '${USER_A}', @From = '2026-11-13', @To = '2026-11-02';`, encoding: 'utf8' });
const r6ok = bad.status !== 0 && /ordered date range are required/.test(bad.stdout + bad.stderr);
console.log(`${r6ok ? 'PASS' : 'FAIL'}  R6  inverted range rejected with THROW`);
if (!r6ok) failed += 1;

if (failed) { console.error(`${failed} case(s) FAILED`); process.exit(1); }
console.log('All report reference cases PASSED.');
