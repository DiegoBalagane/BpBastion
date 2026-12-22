// Merges the Cobertura files of all test projects (one per project, coverlet) into one line-coverage figure per
// production project and overall, and fails when a gate is missed. No dependencies.
//
//   node tools/coverage-gate/merge.mjs <results-directory> [--min-total=85] [--min=BpBastion.Domain=90] [--files=<n>]
//
// A line counts once per source file, covered when any test project hit it. Not counted (not application code):
// EF migrations, compiler-generated files under obj/, the two Program.cs (wiring) and tools/.
import { existsSync, readdirSync, readFileSync, statSync } from 'node:fs';
import { join } from 'node:path';

const args = process.argv.slice(2);
const root = args.find((a) => !a.startsWith('--'));
const option = (name) => args.filter((a) => a.startsWith(`--${name}=`)).map((a) => a.slice(name.length + 3));
if (!root) {
  console.error('usage: merge.mjs <results-directory> [--min-total=N] [--min=Project=N] [--files=N]');
  process.exit(2);
}

const reports = readdirSync(root, { recursive: true })
  .map(String)
  .filter((f) => f.endsWith('coverage.cobertura.xml'))
  .map((f) => join(root, f))
  .filter((f) => statSync(f).isFile());
if (reports.length === 0) {
  console.error(`No coverage.cobertura.xml under ${root}.`);
  process.exit(2);
}

const excluded = [/\/obj\//, /\/Migrations\//, /\/Program\.cs$/];
const files = new Map(); // "BpBastion.X/path.cs" -> Map(line -> hit)
for (const report of reports) {
  const xml = readFileSync(report, 'utf8');
  const sources = [...xml.matchAll(/<source>([^<]*)<\/source>/g)].map((m) => m[1]);
  for (const cls of xml.matchAll(/<class [^>]*filename="([^"]+)"[^>]*>([\s\S]*?)<\/class>/g)) {
    const candidates = [cls[1], ...sources.map((s) => `${s}/${cls[1]}`)].map((p) => p.replace(/[\\/]+/g, '/'));
    // coverlet lists several source roots per report: only the one that holds the file is right.
    const match = candidates.filter((p) => existsSync(p)).map((p) => /(?:^|\/)src\/(BpBastion\.[^/]+\/.+)$/.exec(p)).find(Boolean);
    if (!match || excluded.some((e) => e.test(`/${match[1]}`))) continue;
    const lines = files.get(match[1]) ?? new Map();
    files.set(match[1], lines);
    for (const line of cls[2].matchAll(/<line number="(\d+)" hits="(\d+)"/g)) {
      lines.set(line[1], (lines.get(line[1]) ?? false) || line[2] !== '0');
    }
  }
}

const count = (lines) => ({ covered: [...lines.values()].filter(Boolean).length, valid: lines.size });
const projects = new Map();
const total = { covered: 0, valid: 0 };
const perFile = [];
for (const [file, lines] of files) {
  const c = count(lines);
  perFile.push({ file, ...c, missing: [...lines].filter(([, hit]) => !hit).map(([n]) => Number(n)).sort((a, b) => a - b) });
  const project = file.split('/')[0];
  const p = projects.get(project) ?? { covered: 0, valid: 0 };
  projects.set(project, p);
  for (const t of [p, total]) {
    t.covered += c.covered;
    t.valid += c.valid;
  }
}

const percent = ({ covered, valid }) => (valid === 0 ? 0 : (100 * covered) / valid);
const row = (name, c) => `| ${name} | ${c.covered} / ${c.valid} | ${percent(c).toFixed(1)} % |`;
console.log(`Merged ${reports.length} reports.\n\n| Project | Lines covered | Line coverage |\n|---|---|---|`);
for (const [name, c] of [...projects].sort(([a], [b]) => a.localeCompare(b))) console.log(row(name, c));
console.log(row('**Total**', total));

const top = Number(option('files')[0] ?? 0);
if (top > 0) {
  console.log('\nFiles with the most uncovered lines:');
  for (const f of perFile.sort((a, b) => b.missing.length - a.missing.length).slice(0, top)) {
    if (f.missing.length > 0) console.log(`${f.missing.length}\t${percent(f).toFixed(0)} %\t${f.file}\t${f.missing.join(',')}`);
  }
}

let failed = false;
const gate = (name, actual, minimum) => {
  const ok = actual.valid > 0 && percent(actual) >= minimum;
  console.log(`${ok ? 'PASS' : 'FAIL'} ${name}: ${percent(actual).toFixed(1)} % (minimum ${minimum} %)`);
  failed ||= !ok;
};
console.log('');
for (const minimum of option('min-total')) gate('total', total, Number(minimum));
for (const spec of option('min')) {
  const [name, minimum] = spec.split('=');
  gate(name, projects.get(name) ?? { covered: 0, valid: 0 }, Number(minimum));
}
process.exit(failed ? 1 : 0);
