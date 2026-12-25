// Builds the site, then serves it with Wrangler, so headers and missing pages
// behave as they will on Cloudflare. The build comes first every time, so an old
// copy of the site is never served.
import { spawn, spawnSync } from 'node:child_process';
import { rmSync } from 'node:fs';
import { fileURLToPath } from 'node:url';

const web = fileURLToPath(new URL('..', import.meta.url));
const port = process.argv[2] ?? '8788';

// No telemetry, update check or other calls to outside services
const env = {
  ...process.env,
  ASTRO_TELEMETRY_DISABLED: '1',
  WRANGLER_SEND_METRICS: 'false',
  WRANGLER_SEND_ERROR_REPORTS: 'false',
  WRANGLER_HIDE_BANNER: 'true',
  CLOUDFLARE_CF_FETCH_ENABLED: 'false',
};
const options = { cwd: web, env, stdio: 'inherit' };

rmSync(new URL('../dist', import.meta.url), { recursive: true, force: true });
const build = spawnSync(
  process.execPath,
  ['node_modules/astro/bin/astro.mjs', 'build'],
  options,
);
if (build.status !== 0) process.exit(1);

const server = spawn(
  process.execPath,
  ['node_modules/wrangler/bin/wrangler.js', 'dev', '--ip=127.0.0.1', `--port=${port}`],
  options,
);
server.on('exit', (code) => process.exit(code ?? 1));
