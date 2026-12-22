import { readdirSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import { AxeBuilder } from '@axe-core/playwright';
import { test as base, expect, type Page } from '@playwright/test';

const dist = fileURLToPath(new URL('../dist/', import.meta.url));

// Written out here, not read from public/_headers, so a wrong file fails
export const expectedHeaders = {
  'content-security-policy':
    "default-src 'none'; script-src 'self'; style-src 'self'; img-src 'self'; font-src 'self'; base-uri 'none'; form-action 'self'; frame-ancestors 'none'",
  'x-robots-tag': 'noindex, nofollow',
  'strict-transport-security': 'max-age=31536000',
  'x-content-type-options': 'nosniff',
  'referrer-policy': 'same-origin',
  'x-frame-options': 'DENY',
  'cross-origin-opener-policy': 'same-origin',
  'cross-origin-resource-policy': 'same-origin',
  'permissions-policy': 'camera=(), microphone=(), geolocation=(), payment=(), usb=()',
};

export function builtFiles(): string[] {
  return readdirSync(dist, { recursive: true, withFileTypes: true })
    .filter((entry) => entry.isFile())
    .map((entry) =>
      `${entry.parentPath}/${entry.name}`
        .slice(dist.length)
        .replaceAll('\\', '/')
        .replace(/^\//, ''),
    );
}

export const missingAddress = '/no-such-page';

// Read from the build, so a new page is checked without being listed
export function builtPages() {
  const pages = builtFiles()
    .filter((file) => file.endsWith('.html') && file !== '404.html')
    .map((file) => ({
      path: `/${file.replace(/index\.html$/, '').replace(/\.html$/, '')}`,
      status: 200,
    }));
  expect(pages.map((page) => page.path)).toContain('/');
  return [...pages, { path: missingAddress, status: 404 }];
}

export async function recordViolations(page: Page) {
  const violations: string[] = [];
  await page.exposeFunction('reportViolation', (directive: string) => {
    violations.push(directive);
  });
  await page.addInitScript(() => {
    addEventListener('securitypolicyviolation', (event) => {
      (window as unknown as { reportViolation(directive: string): void }).reportViolation(
        event.effectiveDirective,
      );
    });
  });
  return violations;
}

export async function accessibilityFailures(page: Page) {
  const results = await new AxeBuilder({ page })
    .withTags(['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa', 'wcag22aa'])
    .analyze();
  return results.violations.map((violation) => violation.id);
}

// Every browser test fails if a page asks for anything outside this server
export const test = base.extend<{ outside: string[] }>({
  outside: [
    async ({ context, baseURL }, use) => {
      const outside: string[] = [];
      const own = new URL(baseURL ?? '').origin;
      await context.route(
        (url) => url.origin !== own,
        (route) => {
          outside.push(route.request().url());
          return route.abort();
        },
      );
      await use(outside);
      expect(outside, 'requests to outside this server').toEqual([]);
    },
    { auto: true },
  ],
});
