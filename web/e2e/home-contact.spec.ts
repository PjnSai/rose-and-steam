// The home and contact pages, as a visitor sees them
import { expect, type Page } from '@playwright/test';
import { builtPages, test } from './site';

const blue = 'rgb(227, 242, 249)';
const pink = 'rgb(214, 0, 108)';
const desktop = { width: 1280, height: 800 };
const phone = { width: 375, height: 700 };

async function box(page: Page, selector: string) {
  const found = await page.locator(selector).boundingBox();
  if (!found) throw new Error(`${selector} isn't shown`);
  return found;
}

const main = (page: Page) => page.getByRole('main');

test('the home banner holds the message and a way to the menu', async ({ page }) => {
  await page.setViewportSize(desktop);
  await page.goto('/');

  const banner = page.locator('.banner');
  await expect(banner).toHaveCSS('background-color', blue);
  expect((await box(page, '.banner')).width).toBeGreaterThanOrEqual(1260);
  await expect(banner.getByRole('heading', { level: 1 })).toHaveText(
    'Cakes, baked buns and steamed buns.',
  );

  const button = banner.getByRole('link', { name: 'See the menu' });
  await expect(button).toHaveCSS('background-color', 'rgb(0, 0, 0)');
  await expect(button).toHaveCSS('color', 'rgb(255, 255, 255)');
  await expect(button).toHaveCSS('border-radius', '0px');
  expect((await button.boundingBox())?.height).toBeGreaterThanOrEqual(44);
  await button.click();
  await expect(page).toHaveURL('/menu/');
});

// No picture yet (step 10). One is put in here to see where it would go
for (const [name, size] of Object.entries({ desktop, phone })) {
  test(`the home banner has room for a photo on a ${name}`, async ({ page }) => {
    await page.setViewportSize(size);
    await page.goto('/');

    if (name === 'desktop') {
      const message = await box(page, '.banner .message');
      expect(message.x + message.width).toBeLessThanOrEqual(size.width * 0.55);
    }
    await page.locator('.banner .hero').evaluate((hero) => {
      const photo = document.createElement('img');
      photo.id = 'stand-in';
      photo.alt = 'A cake';
      photo.width = 800;
      photo.height = 600;
      hero.append(photo);
    });
    const message = await box(page, '.banner .message');
    const photo = await box(page, '#stand-in');

    if (name === 'desktop') {
      expect(photo.x).toBeGreaterThanOrEqual(message.x + message.width);
      expect(photo.y).toBeLessThan(message.y + message.height);
    } else {
      expect(photo.y).toBeGreaterThanOrEqual(message.y + message.height);
    }
    expect(photo.x + photo.width).toBeLessThanOrEqual(size.width);
  });
}

// Copied by hand from the leaflet notes
const popular: [string, string, string, string, string][] = [
  ['2', 'Roast Pork Bun', '叉燒餐包', 'Pack of 2', '£4.00'],
  ['8', 'Crispy Top Bun', '菠蘿包', 'Pack of 2', '£3.50'],
  ['10', 'Egg Tart', '蛋撻', 'Box of 4', '£5.20'],
  ['26', 'Steamed Roast Pork Bun', '叉燒蒸包', 'Pack of 4', '£5.00'],
];

test('home lists the popular items as a numbered price list', async ({ page }) => {
  await page.goto('/');

  const section = page.getByRole('region', { name: 'Popular items' });
  const rows = section.getByRole('listitem');
  await expect(rows).toHaveCount(popular.length);
  for (const [i, parts] of popular.entries()) {
    const row = rows.nth(i);
    for (const part of parts) await expect(row).toContainText(part);
    const [number, , chinese] = parts;
    for (const small of [number, chinese]) {
      await expect(row.getByText(small, { exact: true })).toHaveCSS('color', pink);
    }
    await expect(row.getByText(chinese)).toHaveAttribute('lang', 'zh-Hant');
  }
  // Pink is for white only
  await expect(page.locator('body')).toHaveCSS('background-color', 'rgb(255, 255, 255)');
  await expect(section).toHaveCSS('background-color', 'rgba(0, 0, 0, 0)');
});

test('popular items show their stock, and when it was updated', async ({ page }) => {
  await page.goto('/');

  const rows = page.getByRole('region', { name: 'Popular items' }).getByRole('listitem');
  await expect(rows).toHaveCount(popular.length);
  for (const row of await rows.all()) {
    // All four are in stock in the sample data
    await expect(row.getByText('In stock', { exact: true })).toBeVisible();
    await expect(row.getByText('In stock', { exact: true })).toHaveCSS('color', pink);
    await expect(row.getByText('Updated 22 Dec 2026, 9am')).toBeVisible();
  }
});

test('each price ends its row, on the same line as the rest', async ({ page }) => {
  for (const size of [desktop, phone]) {
    await page.setViewportSize(size);
    await page.goto('/');
    const rows = page
      .getByRole('region', { name: 'Popular items' })
      .getByRole('listitem');

    for (const [i, [, , , pack, price]] of popular.entries()) {
      const row = await rows.nth(i).boundingBox();
      const packed = await rows.nth(i).getByText(pack).boundingBox();
      const priced = await rows.nth(i).getByText(price).boundingBox();
      if (!row || !packed || !priced) throw new Error('part of a row is missing');

      const gap = row.x + row.width - (priced.x + priced.width);
      expect(Math.abs(gap), `${size.width} px, row ${i + 1}`).toBeLessThan(1);
      const middle = (at: { y: number; height: number }) => at.y + at.height / 2;
      expect(Math.abs(middle(priced) - middle(packed))).toBeLessThan(3);
    }
  }
});

test('home shows the three steps in order, then hours and where to go', async ({
  page,
}) => {
  await page.goto('/');

  const steps = page.getByRole('region', { name: 'How a custom cake works' });
  await expect(steps.getByRole('heading', { level: 3 })).toHaveText([
    'Choose your cake',
    'Send it to us',
    'We reply',
  ]);
  await expect(page.getByRole('heading', { level: 2 })).toHaveText([
    'Popular items',
    'How a custom cake works',
    'Visit us',
    'Opening hours',
  ]);
});

test('the contact page has everything but the form', async ({ page }) => {
  await page.goto('/contact/');

  await expect(page).toHaveTitle('Contact us | Rose & Steam');
  await expect(page.getByRole('heading', { level: 1 })).toHaveText('Contact us');
  await expect(page.locator('.banner')).toHaveCSS('background-color', blue);
  await expect(
    page.getByRole('navigation', { name: 'Main' }).locator('[aria-current="page"]'),
  ).toHaveText('Contact');
  await expect(main(page)).toContainText(
    "We don't deliver. Please collect from the shop.",
  );
  await expect(main(page).locator('address')).toContainText(
    /12 Lantern Row\s*Exampleton\s*ZZ1 1ZZ/,
  );
  await expect(page.getByRole('heading', { level: 2 })).toHaveText([
    'Visit us',
    'Opening hours',
  ]);
  await expect(page.locator('form, input, textarea')).toHaveCount(0);
});

test('phone numbers can be tapped on both pages', async ({ page }) => {
  await page.setViewportSize(phone);
  for (const path of ['/', '/contact/']) {
    await page.goto(path);

    const numbers: [string, string][] = [
      ['01632 960123', 'tel:01632960123'],
      ['07700 900123', 'tel:07700900123'],
    ];
    for (const [shown, dialled] of numbers) {
      const link = page.getByRole('link', { name: shown });
      await expect(link, path).toHaveAttribute('href', dialled);
      expect((await link.boundingBox())?.height, path).toBeGreaterThanOrEqual(44);
    }
  }
});

test('no page links to a page that is not built', async ({ page, request }) => {
  const targets = new Set<string>();
  for (const { path } of builtPages()) {
    await page.goto(path);
    const links = await page
      .locator('a[href]')
      .evaluateAll((all) => all.map((link) => link.getAttribute('href') ?? ''));
    for (const link of links) {
      expect(link, path).toMatch(/^(\/(?!\/)|#|tel:)/);
      if (link.startsWith('/')) targets.add(link);
    }
  }

  expect(targets).toContain('/contact/');
  for (const target of targets) {
    const response = await request.get(target, { maxRedirects: 0 });
    expect(response.status(), target).toBe(200);
  }
});

test('nothing stands empty where a picture will go', async ({ page }) => {
  await page.setViewportSize(desktop);
  for (const path of ['/', '/contact/']) {
    await page.goto(path);

    await expect(main(page).locator('img, picture, figure'), path).toHaveCount(0);
    const empty = await main(page)
      .locator('*:not(br)')
      .evaluateAll((all) =>
        all
          .filter((element) => !element.textContent?.trim())
          .map((element) => element.outerHTML.slice(0, 80)),
      );
    expect(empty, path).toEqual([]);
    await expect(page.getByText(/gallery/i), path).toHaveCount(0);
  }
});
