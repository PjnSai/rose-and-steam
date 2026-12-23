// The menu's PDF, as a visitor gets it. What is in it is checked in
// tests/menu-pdf.test.ts
import { readFileSync } from 'node:fs';
import { expect } from '@playwright/test';
import { test } from './site';

const address = '/rose-and-steam-menu.pdf';

test.describe('without JavaScript', () => {
  test.use({ javaScriptEnabled: false });

  test('the menu page has a link that downloads the PDF and says its size', async ({
    page,
    request,
  }) => {
    await page.goto('/menu/');
    const link = page
      .getByRole('main')
      .getByRole('link', { name: /^Download menu \(PDF\), \d+ KB$/ });
    await expect(link).toBeVisible();

    const [download] = await Promise.all([page.waitForEvent('download'), link.click()]);

    expect(new URL(download.url()).pathname).toBe(address);
    expect(download.suggestedFilename()).toBe('rose-and-steam-menu.pdf');
    const saved = readFileSync(await download.path());
    expect(saved.subarray(0, 5).toString()).toBe('%PDF-');
    await expect(link).toContainText(`, ${Math.ceil(saved.length / 1000)} KB`);

    const served = await request.get(address);
    expect(served.headers()['content-type']).toBe('application/pdf');
    expect(saved.equals(await served.body())).toBe(true);
  });
});

test('the link is above the menu and easy to tap, on a phone too', async ({ page }) => {
  for (const width of [1280, 320]) {
    await page.setViewportSize({ width, height: 700 });
    await page.goto('/menu/');

    const link = await page.getByRole('link', { name: 'Download menu' }).boundingBox();
    const list = await page.locator('.board').boundingBox();
    if (!link || !list) throw new Error('something is missing');
    expect(link.height, `${width} px`).toBeGreaterThanOrEqual(44);
    expect(link.y + link.height, `${width} px`).toBeLessThan(list.y);
  }
});
