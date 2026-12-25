// PERF-1, PERF-5 and PERF-6: Lighthouse's standard phone test on the built site,
// for speed only. The rules are in measure.ts, and the choice of pages in pages.ts
import { readFileSync, statSync } from 'node:fs';
import { createServer, type AddressInfo } from 'node:net';
import { join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { expect, test } from '@playwright/test';
import lighthouse from 'lighthouse';
import { builtFiles } from '../e2e/site';
import { measurePages, readReport } from './measure';
import { pagesToMeasure, pictureBytes } from './pages';

const dist = fileURLToPath(new URL('../dist/', import.meta.url));

const weigh = (page: string) =>
  pictureBytes(
    readFileSync(join(dist, page, 'index.html'), 'utf8'),
    (picture) => statSync(join(dist, picture)).size,
  );

function freePort(): Promise<number> {
  return new Promise((done, fail) => {
    const server = createServer().once('error', fail);
    server.listen(0, '127.0.0.1', () => {
      const { port } = server.address() as AddressInfo;
      server.close(() => done(port));
    });
  });
}

test('every page measured is within the lab limits', async ({
  playwright,
  launchOptions,
  baseURL,
}, testInfo) => {
  const every = testInfo.project.name === 'every-page';
  const pages = pagesToMeasure(builtFiles(), weigh, every);
  const port = await freePort();
  const browser = await playwright.chromium.launch({
    ...launchOptions,
    args: [...(launchOptions.args ?? []), `--remote-debugging-port=${port}`],
  });

  try {
    // Lighthouse opens its own tab, which only the browser's own rule can cover,
    // so make sure it is on: even "localhost" must be refused
    const elsewhere = new URL(baseURL ?? '');
    elsewhere.hostname = 'localhost';
    const tab = await browser.newPage();
    await expect(tab.goto(elsewhere.href)).rejects.toThrow('ERR_NAME_NOT_RESOLVED');
    await tab.close();

    console.log(`\n${every ? 'Every page' : 'One page of each kind'}: ${pages.length}`);
    const problems = await measurePages(
      pages,
      async (path) => {
        const url = new URL(path, baseURL).href;
        const result = await lighthouse(url, {
          port,
          onlyCategories: ['performance'],
          logLevel: 'error',
        });
        return readReport(result?.lhr, url);
      },
      (line) => console.log(line),
    );

    expect(problems).toEqual([]);
    console.log(`All ${pages.length} pages are within the limits\n`);
  } finally {
    await browser.close();
  }
});
