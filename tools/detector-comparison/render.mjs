import fs from 'node:fs';
const dir = process.argv[2] ?? '.';
const truth = { 'single-spike':'2026-11-22','critical-reading':'2026-11-30','level-shift':'2026-11-05' };
const short = {'critical-threshold':'critical','elevated-streak':'streak','jump-vs-baseline':'jump','mlnet-spike':'ml-spike','mlnet-changepoint':'ml-change'};
const letter = {info:'I',warning:'W',critical:'C'};
for (const s of ['stable','single-spike','critical-reading','rising-trend','level-shift','high-variability','missing-days']) {
  const j = JSON.parse(fs.readFileSync(`${dir}/${s}.json`,'utf8'));
  console.log(`\n### ${s}\n`);
  console.log('| Day | '+j.detectors.map(d=>short[d]??d).join(' | ')+' |');
  console.log('|---|'+j.detectors.map(()=>'---').join('|')+'|');
  const days = j.days.length ? j.days : [];
  for (const d of days) console.log(`| ${d.date}${truth[s]===d.date?' (injected)':''} | `+j.detectors.map(x=>{const c=d.detectors[x];return c?`${letter[c.severity]}${c.alerts>1?'x'+c.alerts:''}`:'.';}).join(' | ')+' |');
  if (!days.length) console.log('| (no day flagged) |'+j.detectors.map(()=>'').join('|')+'|');
  console.log('| **days / alerts** | '+j.totals.map(t=>`${t.daysFlagged} / ${t.alerts}`).join(' | ')+' |');
}
