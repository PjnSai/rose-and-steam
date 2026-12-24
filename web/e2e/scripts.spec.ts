// PERF-2: the JavaScript each page is sent, counted as a browser fetches it, so a
// script that loads other scripts is counted with them
import { randomBytes } from 'node:crypto';
import { gzipSync } from 'node:zlib';
import { expect, type Page, type Response } from '@playwright/test';
import { PAGE_SCRIPT_BYTES } from '../limits';
import { builtPages, test } from './site';

/** Opens a page, and gives the compressed size of each script it was sent */
async function scriptsOn(
  page: Page,
  path: string,
  status = 200,
): Promise<Map<string, number>> {
  const bodies = new Map<string, Promise<Buffer>>();
  const keep = (response: Response) => {
    // By type too, as not every way of loading a script says it is one
    const sent = response.headers()['content-type'] ?? '';
    if (response.request().resourceType() !== 'script' && !/javascript/.test(sent))
      return;
    const { pathname, search } = new URL(response.url());
    bodies.set(pathname + search, response.body());
  };
  page.on('response', keep);
  // A script that loads another is quiet only once that one has arrived too
  const opened = await page.goto(path, { waitUntil: 'networkidle' });
  page.off('response', keep);
  // A page that didn't load would have no scripts, and must not pass
  expect(opened?.status(), path).toBe(status);

  const scripts = new Map<string, number>();
  for (const [address, body] of bodies) {
    scripts.set(address, gzipSync(await body).length);
  }
  // Written into the page itself, which is sent even though the policy stops it
  const inline = await page
    .locator('script:not([src])')
    .evaluateAll((all) =>
      all
        .filter((script) =>
          /^(|module|text\/javascript)$/.test((script as HTMLScriptElement).type),
        )
        .map((script) => script.textContent),
    );
  if (inline.length) scripts.set('inline', gzipSync(inline.join('\n')).length);
  return scripts;
}

const total = (scripts: Map<string, number>) =>
  [...scripts.values()].reduce((sum, bytes) => sum + bytes, 0);

test('no page sends more than 60 KB of JavaScript, compressed', async ({ page }) => {
  for (const { path, status } of builtPages()) {
    const scripts = await scriptsOn(page, path, status);

    expect(total(scripts), `${path}: ${[...scripts.keys()]}`).toBeLessThanOrEqual(
      PAGE_SCRIPT_BYTES,
    );
    // So that a count of nothing everywhere can't pass
    if (path === '/menu/') expect(scripts.size).toBeGreaterThan(0);
  }
});

test('a script is counted with those it loads, however it loads them', async ({
  page,
}) => {
  // Random text, so that it stays large when compressed
  const filler = `/* ${randomBytes(40_000).toString('base64')} */`;
  const files: Record<string, string> = {
    '/planted.js': `import './planted-import.js';
      import('./planted-later.js');
      const added = document.createElement('script');
      added.src = '/planted-added.js';
      document.head.append(added);`,
    '/planted-import.js': filler,
    '/planted-later.js': filler,
    '/planted-added.js': filler,
  };
  for (const [path, body] of Object.entries(files)) {
    await page.route(
      (url) => url.pathname === path,
      (route) => route.fulfill({ contentType: 'text/javascript', body }),
    );
  }
  await page.route(
    (url) => url.pathname === '/',
    async (route) => {
      const response = await route.fetch();
      const body = (await response.text()).replace(
        '</body>',
        '<script type="module" src="/planted.js"></script></body>',
      );
      await route.fulfill({ response, body });
    },
  );

  const scripts = await scriptsOn(page, '/');

  expect([...scripts.keys()].sort()).toEqual(Object.keys(files).sort());
  // SPEC.md's figure, written out so that a looser limit is noticed
  expect(PAGE_SCRIPT_BYTES).toBe(60_000);
  expect(total(scripts)).toBeGreaterThan(PAGE_SCRIPT_BYTES);
});
