import { readFileSync } from 'node:fs';
import { expect } from '@playwright/test';
import {
  accessibilityFailures,
  builtFiles,
  builtPages,
  expectedHeaders,
  missingAddress,
  recordViolations,
  test,
} from './site';

test('every page and file sends the security headers', async ({ request }) => {
  // _headers is Cloudflare's settings file and is never served
  const files = builtFiles()
    .filter((file) => !file.endsWith('.html') && file !== '_headers')
    .map((file) => ({ path: `/${file}`, status: 200 }));

  for (const { path, status } of [...builtPages(), ...files]) {
    const response = await request.get(path, { maxRedirects: 0 });

    expect(response.status(), path).toBe(status);
    expect(response.headers(), path).toMatchObject(expectedHeaders);
  }
});

test('an unknown address shows the not found page', async ({ page }) => {
  for (const path of [missingAddress, '/no/such/page.html?x=1']) {
    const response = await page.goto(path);

    expect(response?.status(), path).toBe(404);
    expect(response?.headers(), path).toMatchObject(expectedHeaders);
    await expect(page.getByRole('heading', { name: 'Page not found' })).toBeVisible();
    await expect(page.getByRole('link', { name: 'Go to the home page' })).toHaveAttribute(
      'href',
      '/',
    );
  }
});

test('no page breaks the content policy or fails accessibility checks', async ({
  page,
}) => {
  const violations = await recordViolations(page);
  const errors: string[] = [];
  page.on('pageerror', (error) => errors.push(error.message));

  for (const { path } of builtPages()) {
    await page.goto(path);

    expect(await accessibilityFailures(page), path).toEqual([]);
    expect(violations, path).toEqual([]);
    expect(errors, path).toEqual([]);
  }
});

test('the built site has no inline code and no planted test faults', () => {
  const files = builtFiles();
  expect(files).toContain('404.html');

  for (const file of files) {
    const text = readFileSync(new URL(`../dist/${file}`, import.meta.url), 'utf8');
    expect(text, file).not.toContain('planted');
    if (!file.endsWith('.html')) continue;

    const tags = text.match(/<[a-z][^>]*>/gi) ?? [];
    const inline = tags.filter(
      (tag) =>
        /^<style/i.test(tag) ||
        (/^<script/i.test(tag) && !/\ssrc=/i.test(tag)) ||
        /\s(style|on[a-z]+)=/i.test(tag),
    );
    expect(inline, file).toEqual([]);
  }
});
