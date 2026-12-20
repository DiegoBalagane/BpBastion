// Regenerates src/api/schema.d.ts from the Api OpenAPI document.
//   npm run api:gen                       -> uses the committed snapshot openapi/openapi.json
//   API_URL=http://127.0.0.1:5103 npm run api:gen -- --fetch
//                                         -> downloads a fresh snapshot from a running Development Api first
import { spawnSync } from 'node:child_process';
import { mkdir, writeFile } from 'node:fs/promises';

const snapshot = 'openapi/openapi.json';
if (process.argv.includes('--fetch')) {
  const base = process.env.API_URL ?? 'http://127.0.0.1:5103';
  const res = await fetch(`${base}/openapi/v1.json`);
  if (!res.ok) throw new Error(`OpenAPI download failed: HTTP ${res.status}`);
  await mkdir('openapi', { recursive: true });
  await writeFile(snapshot, JSON.stringify(await res.json(), null, 2) + '\n');
  console.log(`Snapshot updated from ${base}`);
}
const run = spawnSync('npx', ['openapi-typescript', snapshot, '-o', 'src/api/schema.d.ts'], {
  stdio: 'inherit',
  shell: true,
});
process.exit(run.status ?? 1);
