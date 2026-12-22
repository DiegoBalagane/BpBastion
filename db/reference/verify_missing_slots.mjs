// Reference check of bp.usp_GetMissingSlots (S08, ADR 0024): builds a fixture of users with different zones, slot times,
// graces, opt-out, sessions, reminders and registration times, calls the procedure for a list of "as of" instants and
// compares the rows with expectations computed here in plain JavaScript (Intl for the zone arithmetic), independently of
// the T-SQL. Prints PASS/FAIL per case and exits non-zero on any mismatch.
// Usage: node db/reference/verify_missing_slots.mjs [database=BpBastion] [container=bpbastion-mssql-1]
// The SA password is read from deploy/.env (never printed). Run only against a migrated NON-production database: the
// fixture deletes and re-creates its own fixed user ids (f1f1f1f1-0000-4000-8000-0000000008NN), removes them again at the
// end, and touches nothing else (bp.TimeZoneMap rows it adds are harmless shared reference data).
import { readFileSync } from 'node:fs';
import { spawnSync } from 'node:child_process';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';

const here = dirname(fileURLToPath(import.meta.url));
const database = process.argv[2] ?? 'BpBastion';
const container = process.argv[3] ?? 'bpbastion-mssql-1';
const password = /^MSSQL_SA_PASSWORD=(.*)$/m.exec(readFileSync(join(here, '..', '..', 'deploy', '.env'), 'utf8'))?.[1]?.trim();
if (!password) throw new Error('MSSQL_SA_PASSWORD not found in deploy/.env');

const id = (n) => `f1f1f1f1-0000-4000-8000-${String(800 + n).padStart(12, '0')}`;
const MAX_OVERDUE_MIN = 720;
// Zone map rows the fixture guarantees (independent of what the Worker has synchronised). 'Etc/Unmapped' has none.
const ZONE_MAP = { 'Europe/Warsaw': 'Central European Standard Time', 'America/New_York': 'Eastern Standard Time', 'Asia/Kolkata': 'India Standard Time' };

// settings: null = no row (defaults 07:00 / 20:00 / 120 min Europe/Warsaw)
const DEFAULTS = { zone: 'Europe/Warsaw', morning: '07:00', evening: '20:00', grace: 120 };
const users = [
  { n: 1, name: 'default-no-settings', settings: null },
  { n: 2, name: 'new-york', settings: { zone: 'America/New_York', morning: '06:30', evening: '21:00', grace: 60 } },
  { n: 3, name: 'kolkata', settings: { zone: 'Asia/Kolkata', morning: '08:00', evening: '19:30', grace: 90 } },
  { n: 4, name: 'opted-out', settings: { ...DEFAULTS, optOut: true } },
  { n: 5, name: 'measured-morning-jun10', settings: null, sessions: [{ date: '2026-06-10', slot: 1 }] },
  { n: 6, name: 'already-reminded-morning-jun10', settings: null, reminders: [{ date: '2026-06-10', slot: 1 }] },
  { n: 7, name: 'registered-after-slots', settings: null, createdAtUtc: '2026-06-10T06:00:00' },
  { n: 8, name: 'unmapped-zone', settings: { zone: 'Etc/Unmapped', morning: '07:00', evening: '20:00', grace: 120 } },
  { n: 9, name: 'grace-past-midnight', settings: { zone: 'Europe/Warsaw', morning: '07:00', evening: '20:00', grace: 600 } },
  { n: 10, name: 'no-consent', settings: null, noConsent: true },
];
const CREATED = '2026-01-01T00:00:00';
// Keep in step with HealthDataConsentPolicy.CurrentVersion (ADR 0042).
const CONSENT_VERSION = '2026-12-22';
const cases = [
  ['A1 morning of Jun 10, 08:00 Warsaw: not due yet; yesterday evening still within 12 h', '2026-06-10T06:00:00'],
  ['A2 30 minutes after the Warsaw morning deadline', '2026-06-10T07:30:00'],
  ['A3 exactly at the deadline (strictly after required)', '2026-06-10T07:00:00'],
  ['A4 one second after the deadline', '2026-06-10T07:00:01'],
  ['A5 spring-forward day, 30 s after the 09:00 CEST (+2) deadline (a +1 offset would not fire yet)', '2026-03-29T07:00:30'],
  ['A6 spring-forward day, exactly 09:00 CEST', '2026-03-29T07:00:00'],
  ['A7 fall-back day, 08:30Z = 09:30 CET (+1), past the 09:00 deadline', '2026-10-25T08:30:00'],
  ['A8 fall-back day, 07:30Z: deadline is 09:00 CET = 08:00Z, not reached (a +2 offset would fire)', '2026-10-25T07:30:00'],
  ['A9 stale morning (15 h) dropped, evening (2 h) kept', '2026-06-10T22:00:00'],
  ['A10 grace past midnight: evening deadline 06:00 next day', '2026-06-11T05:00:00'],
  ['A11 everything old: 2026-06-12T12:00Z', '2026-06-12T12:00:00'],
];

// ---------- expectations (plain arithmetic, no T-SQL semantics reused) ----------
const dtf = new Map();
const parts = (ms, zone) => {
  if (!dtf.has(zone)) dtf.set(zone, new Intl.DateTimeFormat('en-GB', { timeZone: zone, hourCycle: 'h23', year: 'numeric', month: '2-digit', day: '2-digit', hour: '2-digit', minute: '2-digit', second: '2-digit' }));
  const o = Object.fromEntries(dtf.get(zone).formatToParts(new Date(ms)).map((p) => [p.type, p.value]));
  return { y: +o.year, mo: +o.month, d: +o.day, h: +o.hour, mi: +o.minute, s: +o.second };
};
const offsetMs = (ms, zone) => { const p = parts(ms, zone); return Date.UTC(p.y, p.mo - 1, p.d, p.h, p.mi, p.s) - Math.floor(ms / 1000) * 1000; };
const localToUtc = (y, mo, d, minutes, zone) => { // not used on DST gaps/overlaps by any case
  const wall = Date.UTC(y, mo - 1, d, 0, minutes, 0);
  let guess = wall - offsetMs(wall, zone);
  guess = wall - offsetMs(guess, zone);
  return guess;
};
const iso = (ms) => new Date(ms).toISOString().slice(0, 19);
const hm = (t) => { const [h, m] = t.split(':').map(Number); return h * 60 + m; };

const expectedFor = (asOf) => {
  const asOfMs = Date.parse(`${asOf}Z`);
  const rows = [];
  for (const u of users) {
    const s = u.settings ?? DEFAULTS;
    if (u.noConsent || s.optOut || !ZONE_MAP[s.zone]) continue;
    const today = parts(asOfMs, s.zone);
    for (let back = -1; back <= 4; back++) { // wider than the procedure's three candidate days, on purpose
      const base = Date.UTC(today.y, today.mo - 1, today.d - back);
      const dd = new Date(base);
      const y = dd.getUTCFullYear(), mo = dd.getUTCMonth() + 1, d = dd.getUTCDate();
      for (const slot of [1, 2]) {
        const startMin = hm(slot === 1 ? s.morning : s.evening);
        const start = localToUtc(y, mo, d, startMin, s.zone);
        const deadline = localToUtc(y, mo, d, startMin + s.grace, s.zone);
        const date = `${y}-${String(mo).padStart(2, '0')}-${String(d).padStart(2, '0')}`;
        if (!(deadline < asOfMs && asOfMs <= deadline + MAX_OVERDUE_MIN * 60000)) continue;
        if (Date.parse(`${u.createdAtUtc ?? CREATED}Z`) > start) continue;
        if ((u.sessions ?? []).some((x) => x.date === date && x.slot === slot)) continue;
        if ((u.reminders ?? []).some((x) => x.date === date && x.slot === slot)) continue;
        rows.push(`${id(u.n)}|${date}|${slot}|${iso(deadline)}`);
      }
    }
  }
  return rows.sort();
};

// ---------- SQL ----------
const ids = users.map((u) => `'${id(u.n)}'`).join(', ');
const q = (v) => (v === null || v === undefined ? 'NULL' : `'${v}'`);
const fixture = `
SET NOCOUNT ON; SET XACT_ABORT ON;
BEGIN TRANSACTION;
DELETE FROM bp.ReminderSent WHERE UserId IN (${ids});
DELETE FROM bp.MeasurementDay WHERE UserId IN (${ids});
DELETE FROM bp.ReadingRevision WHERE UserId IN (${ids});
DELETE FROM bp.UserSettings WHERE UserId IN (${ids});
DELETE FROM auth.[User] WHERE Id IN (${ids});
${users.map((u) => `INSERT INTO auth.[User] (Id, DisplayName, CreatedAtUtc, UserName, NormalizedUserName, Email, NormalizedEmail, EmailConfirmed, PhoneNumberConfirmed, TwoFactorEnabled, LockoutEnabled, AccessFailedCount)
VALUES ('${id(u.n)}', 'ref ${u.name}', '${u.createdAtUtc ?? CREATED}', 'ref-slots-${u.n}@example.test', 'REF-SLOTS-${u.n}@EXAMPLE.TEST', 'ref-slots-${u.n}@example.test', 'REF-SLOTS-${u.n}@EXAMPLE.TEST', 1, 0, 0, 0, 0);`).join('\n')}
${users.filter((u) => !u.noConsent).map((u) => `INSERT INTO auth.HealthDataConsent (Id, UserId, Version, GrantedAtUtc)
VALUES (NEWID(), '${id(u.n)}', '${CONSENT_VERSION}', '${CREATED}');`).join('\n')}
${users.filter((u) => u.settings).map((u) => `INSERT INTO bp.UserSettings (UserId, TimeZoneId, MorningSlotTime, EveningSlotTime, GraceMinutes, ReminderOptOut)
VALUES ('${id(u.n)}', '${u.settings.zone}', '${u.settings.morning}', '${u.settings.evening}', ${u.settings.grace}, ${u.settings.optOut ? 1 : 0});`).join('\n')}
${users.flatMap((u) => (u.sessions ?? []).map((s, i) => {
  const day = `00000081-0000-0000-0000-${String(u.n * 100 + i).padStart(12, '0')}`;
  const ses = `00000082-0000-0000-0000-${String(u.n * 100 + i).padStart(12, '0')}`;
  const rd = `00000083-0000-0000-0000-${String(u.n * 100 + i).padStart(12, '0')}`;
  return `INSERT INTO bp.MeasurementDay (Id, UserId, LocalDate) VALUES ('${day}', '${id(u.n)}', '${s.date}');
INSERT INTO bp.Session (Id, DayId, Slot) VALUES ('${ses}', '${day}', ${s.slot});
INSERT INTO bp.Reading (Id, SessionId, Systolic, Diastolic, Pulse, MeasuredAtUtc, Ordinal, IsBackfilled, Note)
VALUES ('${rd}', '${ses}', 120, 80, NULL, '${s.date}T06:00:00', 1, 0, NULL);`;
})).join('\n')}
${users.flatMap((u) => (u.reminders ?? []).map((r, i) => `INSERT INTO bp.ReminderSent (Id, UserId, LocalDate, Slot, DueAtUtc, CreatedAtUtc)
VALUES ('00000084-0000-0000-0000-${String(u.n * 100 + i).padStart(12, '0')}', '${id(u.n)}', '${r.date}', ${r.slot}, '${r.date}T07:00:00', '${r.date}T07:00:00');`)).join('\n')}
${Object.entries(ZONE_MAP).map(([iana, win]) => `IF NOT EXISTS (SELECT 1 FROM bp.TimeZoneMap WHERE IanaId = '${iana}') INSERT INTO bp.TimeZoneMap (IanaId, WindowsId) VALUES ('${iana}', '${win}');`).join('\n')}
DELETE FROM bp.TimeZoneMap WHERE IanaId = 'Etc/Unmapped';
COMMIT TRANSACTION;
`;
const cleanup = `BEGIN TRANSACTION;
DELETE FROM bp.ReminderSent WHERE UserId IN (${ids});
DELETE FROM bp.MeasurementDay WHERE UserId IN (${ids});
DELETE FROM bp.ReadingRevision WHERE UserId IN (${ids});
DELETE FROM bp.UserSettings WHERE UserId IN (${ids});
DELETE FROM auth.[User] WHERE Id IN (${ids});
COMMIT TRANSACTION;`;
const sql = `${fixture}
SET NOCOUNT ON;
CREATE TABLE #r (UserId uniqueidentifier, LocalDate date, Slot tinyint, DeadlineUtc datetime2(0), Seq int IDENTITY(1,1) PRIMARY KEY);
${cases.map(([, asOf], i) => `PRINT '##CASE ${i}';
DELETE FROM #r;
INSERT INTO #r (UserId, LocalDate, Slot, DeadlineUtc) EXEC bp.usp_GetMissingSlots @AsOfUtc = '${asOf}', @MaxRows = 100000, @ConsentVersion = '${CONSENT_VERSION}';
SELECT LOWER(CAST(UserId AS char(36))), CONVERT(char(10), LocalDate, 23), Slot, CONVERT(char(19), DeadlineUtc, 126) FROM #r WHERE UserId IN (${ids}) ORDER BY Seq;`).join('\n')}
DROP TABLE #r;
-- The fixture users must not outlive the check: a running Worker would e-mail them.
${cleanup}
`;
const run = spawnSync('docker', ['exec', '-i', '-e', `SQLCMDPASSWORD=${password}`, container, '/opt/mssql-tools18/bin/sqlcmd',
  '-S', 'localhost', '-U', 'sa', '-C', '-I', '-b', '-d', database, '-s', '|', '-h', '-1', '-W'], { input: sql, encoding: 'utf8', maxBuffer: 64 * 1024 * 1024, env: { ...process.env, MSYS_NO_PATHCONV: '1' } });
if (run.status !== 0) { console.error(run.stdout, run.stderr); throw new Error('sqlcmd failed'); }

const actual = cases.map(() => []);
let cur = -1;
for (const raw of run.stdout.split(/\r?\n/)) {
  const line = raw.trim();
  if (line.startsWith('##CASE ')) { cur = Number(line.slice(7)); continue; }
  if (cur < 0 || line === '' || /^\(\d+ rows? affected\)$/.test(line)) continue;
  actual[cur].push(line);
}

let failed = 0;
cases.forEach(([label, asOf], i) => {
  const want = expectedFor(asOf);
  const got = [...actual[i]].sort();
  // ordering contract: deadlines never decrease down the result
  const deadlines = actual[i].map((l) => l.split('|')[3]);
  const ordered = deadlines.every((d, k) => k === 0 || deadlines[k - 1] <= d);
  const ok = JSON.stringify(want) === JSON.stringify(got) && ordered;
  if (!ok) failed++;
  console.log(`${ok ? 'PASS' : 'FAIL'}  ${label}  (${got.length} rows, as of ${asOf}Z)`);
  if (!ok) { console.log('  expected:', want); console.log('  actual:  ', got); if (!ordered) console.log('  rows are not ordered by deadline'); }
});
console.log(failed === 0 ? `\nAll ${cases.length} cases PASS` : `\n${failed} of ${cases.length} cases FAILED`);
process.exit(failed === 0 ? 0 : 1);
