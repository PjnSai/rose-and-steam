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

test('home opens with a photo across the page, and a way to the menu', async ({
  page,
}) => {
  await page.setViewportSize(desktop);
  await page.goto('/');

  await expect(page.locator('.shop img')).toBeVisible();
  expect((await box(page, '.shop img')).width).toBeGreaterThanOrEqual(1260);

  const panel = page.locator('.shop .message');
  await expect(panel).toHaveCSS('background-color', 'rgb(255, 255, 255)');
  await expect(panel.getByRole('heading', { level: 1 })).toHaveText(
    'Baked buns, steamed buns and cakes.',
  );
  const button = panel.getByRole('link', { name: 'See the menu' });
  await expect(button).toHaveCSS('background-color', 'rgb(0, 0, 0)');
  await expect(button).toHaveCSS('color', 'rgb(255, 255, 255)');
  await expect(button).toHaveCSS('border-radius', '0px');
  expect((await button.boundingBox())?.height).toBeGreaterThanOrEqual(44);
  await button.click();
  await expect(page).toHaveURL('/menu/');
});

test('the message panel is over the lower edge of the photo, or below it on a phone', async ({
  page,
}) => {
  for (const size of [desktop, phone]) {
    await page.setViewportSize(size);
    await page.goto('/');
    const photo = await box(page, '.shop img');
    const panel = await box(page, '.shop .message');
    const edge = photo.y + photo.height;

    if (size === desktop) {
      expect(panel.y).toBeLessThan(edge - 40);
      expect(panel.y).toBeGreaterThan(photo.y);
      expect(panel.y + panel.height).toBeGreaterThan(edge);
      // A panel over the photo, not a band across it
      expect(panel.width).toBeLessThan(size.width * 0.6);
      // Room between the words and the edge of the panel, and the words still
      // line up with the headings further down
      const words = await box(page, '.shop h1');
      expect(words.x - panel.x).toBeGreaterThanOrEqual(16);
      expect(words.x).toBeCloseTo((await box(page, '.popular h2 >> nth=0')).x, 0);
    } else {
      expect(panel.y).toBeGreaterThanOrEqual(edge);
    }
    expect(panel.x + panel.width).toBeLessThanOrEqual(size.width);
  }
});

// Copied by hand from the leaflet notes
const popular: [string, string, string, string, string][] = [
  ['8', 'Crispy Top Bun', '菠蘿包', 'Pack of 2', '£3.50'],
  ['10', 'Egg Tart', '蛋撻', 'Box of 4', '£5.20'],
  ['27', 'Steamed Chinese Sausage Bun', '臘腸蒸包', 'Pack of 2', '£3.60'],
  ['32', 'Steamed Glutinous Rice Roll', '糯米卷', 'Pack of 4', '£5.00'],
];

// The sample's popular items are two baked and two steamed
const parts = [
  {
    name: 'Baked buns 餐包類',
    link: 'See all baked buns',
    to: '/menu/#baked',
    at: [0, 1],
  },
  {
    name: 'Steamed buns 蒸包類',
    link: 'See all steamed buns',
    to: '/menu/#steamed',
    at: [2, 3],
  },
];
const part = (page: Page, name: string) =>
  page.getByRole('region', { name, exact: true });

test('home shows the popular buns under their headings, with large photos', async ({
  page,
}) => {
  await page.setViewportSize(desktop);
  await page.goto('/');

  for (const { name, at } of parts) {
    const rows = part(page, name).getByRole('listitem');
    await expect(rows).toHaveCount(at.length);
    for (const [i, which] of at.entries()) {
      const row = rows.nth(i);
      const facts = popular[which];
      if (!facts) throw new Error('no such popular item');
      for (const fact of facts) await expect(row).toContainText(fact);
      const [number, , chinese] = facts;
      for (const small of [number, chinese]) {
        await expect(row.getByText(small, { exact: true })).toHaveCSS('color', pink);
      }
      await expect(row.getByText(chinese)).toHaveAttribute('lang', 'zh-Hant');

      // The photo is large, and above the words
      const photo = await row.locator('img').boundingBox();
      const words = await row.locator('.names').boundingBox();
      if (!photo || !words) throw new Error('part of a card is missing');
      expect(photo.width).toBeGreaterThanOrEqual(300);
      expect(words.y).toBeGreaterThanOrEqual(photo.y + photo.height);
    }
  }
  // Pink is for white only
  await expect(page.locator('body')).toHaveCSS('background-color', 'rgb(255, 255, 255)');
  await expect(part(page, parts[0]?.name ?? '')).toHaveCSS(
    'background-color',
    'rgba(0, 0, 0, 0)',
  );
});

test('popular items are two across on a wide screen, and stack on a phone', async ({
  page,
}) => {
  for (const size of [desktop, phone]) {
    await page.setViewportSize(size);
    await page.goto('/');
    await page.evaluate(() => document.fonts.ready);

    for (const { name } of parts) {
      const list = await part(page, name).locator('.cards').boundingBox();
      const cards = part(page, name).locator('.cards > li');
      await expect(cards).toHaveCount(2);
      const first = await cards.first().boundingBox();
      const second = await cards.last().boundingBox();
      if (!list || !first || !second) throw new Error('part of a row is missing');

      const label = `${name}, ${size.width} px`;
      const end = list.x + list.width;
      expect(first.x, label).toBeCloseTo(list.x, 0);
      expect(second.x + second.width, label).toBeCloseTo(end, 0);
      if (size === desktop) {
        expect(second.y, label).toBeCloseTo(first.y, 0);
        expect(second.width, label).toBeCloseTo(first.width, 0);
        // Side by side with only a thin gap between
        const gap = second.x - (first.x + first.width);
        expect(gap, label).toBeGreaterThan(0);
        expect(gap, label).toBeLessThanOrEqual(24);
      } else {
        expect(second.x, label).toBeCloseTo(first.x, 0);
        expect(first.width, label).toBeCloseTo(list.width, 0);
        expect(second.y, label).toBeGreaterThanOrEqual(first.y + first.height);
      }
    }
  }
});

test("popular items' names start at the same place, whatever their numbers", async ({
  page,
}) => {
  const browser = await page.context().newCDPSession(page);
  await browser.send('Page.enable');
  const inLetters: number[] = [];
  for (const [width, standard] of [
    [1280, 16],
    [375, 16],
    [320, 16],
    [1280, 32],
    [320, 32],
  ] as const) {
    await browser.send('Page.setFontSizes', { fontSizes: { standard } });
    await page.setViewportSize({ width, height: 800 });
    await page.goto('/');
    await page.evaluate(() => document.fonts.ready);
    const starts = () =>
      page.locator('.cards > li').evaluateAll((cards) =>
        cards.map((card) => {
          const number = document.createRange();
          number.selectNodeContents(card.querySelector('.number') as Element);
          const name = (
            card.querySelector('.english') as Element
          ).getBoundingClientRect();
          return {
            name: name.left - card.getBoundingClientRect().left,
            room: name.left - number.getBoundingClientRect().right,
          };
        }),
      );
    const label = `${width} px, ${standard} px text`;

    const before = await starts();
    expect(before, label).toHaveLength(4);
    // The shortest number and the widest the data allows
    await page.locator('.cards .number').evaluateAll((all) => {
      for (const [i, text] of ['1', '999W'].entries()) {
        (all[i] as Element).textContent = text;
      }
    });
    for (const { name, room } of [...before, ...(await starts())]) {
      expect(Math.abs(name - (before[0]?.name ?? 0)), label).toBeLessThan(1);
      expect(room, label).toBeGreaterThan(0);
    }
    // The room for a number grows with the visitor's text
    inLetters.push((before[0]?.name ?? 0) / standard);
    expect(inLetters.at(-1), label).toBeCloseTo(inLetters[0] ?? 0, 1);
  }
});

test('each part of the popular items links to the rest of it on the menu', async ({
  page,
}) => {
  for (const width of [1280, 390]) {
    await page.setViewportSize({ width, height: 800 });
    for (const { name, link, to } of parts) {
      await page.goto('/');
      const rest = part(page, name).getByRole('link', { name: link });
      expect((await rest.boundingBox())?.height).toBeGreaterThanOrEqual(44);
      await rest.click();

      await expect(page).toHaveURL(to);
      const heading = page.getByRole('heading', { level: 2, name });
      await expect(heading).toBeInViewport();
      await page.evaluate(() => document.fonts.ready);
      // Near the top, with at least 1rem above it
      const top = (await heading.boundingBox())?.y;
      expect(top, `${name}, ${width} px`).toBeGreaterThanOrEqual(16);
      expect(top, `${name}, ${width} px`).toBeLessThanOrEqual(64);
    }
  }
});

test('popular items show their stock, and when it was updated', async ({ page }) => {
  await page.goto('/');

  const rows = page.locator('.cards > li');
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
    // The headline can re-wrap as the font arrives, which moves every row
    await page.evaluate(() => document.fonts.ready);
    const rows = page.locator('.cards > li');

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

test('the custom cakes band has one large photo beside its words', async ({ page }) => {
  for (const size of [desktop, phone]) {
    await page.setViewportSize(size);
    await page.goto('/');

    await expect(page.locator('.band')).toHaveCSS('background-color', blue);
    expect((await box(page, '.band')).width).toBeGreaterThanOrEqual(size.width - 20);
    // The row of smaller ones under it has its own tests, in gallery.spec.ts
    const large = '.band img:not(li img)';
    await expect(page.locator(large)).toHaveCount(1);
    const words = await box(page, '.band .words');
    const photo = await box(page, large);
    if (size === desktop) {
      expect(photo.width).toBeGreaterThanOrEqual(400);
      expect(photo.x).toBeGreaterThanOrEqual(words.x + words.width);
    } else {
      expect(photo.width).toBeGreaterThanOrEqual(size.width - 60);
      expect(photo.y).toBeGreaterThanOrEqual(words.y + words.height);
    }
  }
});

// With no gallery cakes there is no picture at all (tests/pages-data.test.ts).
// Taking them out here shows that no room is kept for them
test('without its photos the band leaves no gap', async ({ page }) => {
  for (const size of [desktop, phone]) {
    await page.setViewportSize(size);
    await page.goto('/');
    await page
      .locator('.band img, .band ul')
      .evaluateAll((all) => all.forEach((photo) => photo.remove()));

    const band = await box(page, '.band');
    const words = await box(page, '.band .words');
    const above = words.y - band.y;
    const below = band.y + band.height - (words.y + words.height);
    expect(Math.abs(above - below)).toBeLessThan(1);
  }
});

test('home shows buns, then custom cakes and how one works, then the shop', async ({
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
    'Baked buns 餐包類',
    'Steamed buns 蒸包類',
    'Custom cakes',
    'How a custom cake works',
    'Visit us',
    'Opening hours',
  ]);
  // Straight after the band, with nothing between
  await expect(page.locator('.band + section h2')).toHaveText('How a custom cake works');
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

test('nothing on home or contact stands empty', async ({ page }) => {
  await page.setViewportSize(desktop);
  for (const path of ['/', '/contact/']) {
    await page.goto(path);

    // Contact has no pictures
    if (path === '/contact/') {
      await expect(main(page).locator('img, picture, figure'), path).toHaveCount(0);
    }
    const empty = await main(page)
      .locator('*:not(br, img)')
      .evaluateAll((all) =>
        all
          // A photo that is a link has no text, but isn't empty
          .filter((element) => !element.textContent?.trim())
          .filter((element) => !element.querySelector('img[alt]:not([alt=""])'))
          .map((element) => element.outerHTML.slice(0, 80)),
      );
    expect(empty, path).toEqual([]);
    // The main menu's link, and on home the one in the band
    await expect(page.getByText(/gallery/i), path).toHaveText(
      path === '/' ? ['Gallery', 'See the gallery'] : ['Gallery'],
    );
  }
});

// Windows high contrast replaces the colours, so a black box would vanish
test('in high contrast, "See the menu" keeps a box around it', async ({ page }) => {
  await page.goto('/');
  const button = main(page).getByRole('link', { name: 'See the menu' });
  const edge = () =>
    button.evaluate((element) => {
      const style = getComputedStyle(element);
      return {
        line: style.borderTopStyle,
        width: parseFloat(style.borderTopWidth),
        colour: style.borderTopColor,
        words: style.color,
      };
    });
  // In normal colours there is no border, as before
  expect((await edge()).line).toBe('none');

  await page.emulateMedia({ forcedColors: 'active' });
  const forced = await edge();

  expect(forced.line).toBe('solid');
  expect(forced.width).toBeGreaterThanOrEqual(2);
  // The same system colour as the words, so it shows on any high contrast theme
  expect(forced.colour).toBe(forced.words);
});
