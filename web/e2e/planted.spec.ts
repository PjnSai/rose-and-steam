// Shows that the browser checks can fail. The faults are added to the page as it
// reaches the browser, so they never exist in the built site.
import { expect, type Page } from '@playwright/test';
import { accessibilityFailures, recordViolations, test } from './site';

async function plant(
  page: Page,
  html: string,
  files: Record<string, { type: string; body: string }> = {},
  { keepPolicy = true } = {},
) {
  await page.route(
    (url) => url.pathname === '/',
    async (route) => {
      const response = await route.fetch();
      const headers = response.headers();
      if (!keepPolicy) delete headers['content-security-policy'];
      const body = (await response.text()).replace('</body>', `${html}</body>`);
      await route.fulfill({ response, headers, body });
    },
  );
  for (const [path, file] of Object.entries(files)) {
    await page.route(
      (url) => url.pathname === path,
      (route) => route.fulfill({ contentType: file.type, body: file.body }),
    );
  }
  await page.goto('/');
}

const scripts = `
  <script>window.plantedInline = true</script>
  <button onclick="window.plantedHandler = true">planted</button>
  <script src="/planted.js"></script>`;

const scriptFile = {
  '/planted.js': {
    type: 'text/javascript',
    body: `window.plantedFile = true;
      try { window.plantedEval = eval('true'); }
      catch (error) { window.plantedEvalError = error.name; }`,
  },
};

async function whatRan(page: Page) {
  await page.getByRole('button', { name: 'planted' }).click();
  return page.evaluate(() => {
    const found = window as unknown as Record<string, unknown>;
    return {
      file: found.plantedFile,
      inline: found.plantedInline,
      handler: found.plantedHandler,
      eval: found.plantedEval,
      evalError: found.plantedEvalError,
    };
  });
}

test('planted inline script and eval are blocked', async ({ page }) => {
  const violations = await recordViolations(page);
  await plant(page, scripts, scriptFile);

  // Our own script file runs, so it is the policy that stops the rest
  expect(await whatRan(page)).toEqual({ file: true, evalError: 'EvalError' });
  await expect
    .poll(() => [...new Set(violations)].sort())
    .toEqual(['script-src', 'script-src-attr', 'script-src-elem']);
});

test('without the policy the same planted scripts run', async ({ page }) => {
  await plant(page, scripts, scriptFile, { keepPolicy: false });

  expect(await whatRan(page)).toEqual({
    file: true,
    inline: true,
    handler: true,
    eval: true,
  });
});

// A style attribute would be blocked by the policy and prove nothing, so the
// faults below come from a stylesheet file
function stylesheet(body: string) {
  return { '/planted.css': { type: 'text/css', body } };
}

const link = '<link rel="stylesheet" href="/planted.css">';

test('a planted contrast fault fails', async ({ page }) => {
  await plant(
    page,
    `${link}<p class="faint">planted</p>`,
    stylesheet('.faint { color: #ccc; background: #fff; }'),
  );

  expect(await accessibilityFailures(page)).toContain('color-contrast');
});

test('a planted WCAG 2.2 fault, tiny targets, fails', async ({ page }) => {
  await plant(
    page,
    `${link}<p><button aria-label="planted one"></button><button aria-label="planted two"></button></p>`,
    stylesheet('button { width: 10px; height: 10px; margin: 0; padding: 0; border: 0; }'),
  );

  expect(await accessibilityFailures(page)).toContain('target-size');
});

test('a request to another address is caught', async ({ page, outside }) => {
  // .invalid never exists, and the request is stopped before it leaves
  const address = 'http://elsewhere.invalid/planted.png';
  await plant(page, `<img alt="planted" src="${address}">`, {}, { keepPolicy: false });

  await expect.poll(() => outside).toEqual([address]);
  outside.length = 0;
});
