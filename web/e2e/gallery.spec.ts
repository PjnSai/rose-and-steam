// The photo wall, its groups and pages, and the page for each cake
import { expect, type Locator, type Page } from '@playwright/test';
import { test } from './site';

const pink = 'rgb(214, 0, 108)';

// Worked out by hand from the sample data
const groups = {
  All: { path: '/gallery/', cakes: Array.from({ length: 27 }, (_, i) => i + 1) },
  Fruit: {
    path: '/gallery/fruit/',
    cakes: [1, 6, 7, 9, 12, 13, 16, 17, 18, 20, 22, 23, 25, 26, 27],
  },
  Flowers: { path: '/gallery/flowers/', cakes: [2, 5, 10, 15, 18, 21, 27] },
  Chocolate: { path: '/gallery/chocolate/', cakes: [3, 7, 11, 17, 22, 23] },
  "Children's": { path: '/gallery/childrens/', cakes: [4, 8, 14, 19, 24] },
  Tiered: { path: '/gallery/tiered/', cakes: [5, 11, 13, 19, 21, 26] },
};

const wall = (page: Page) => page.locator('.wall');
const groupLinks = (page: Page) => page.getByRole('navigation', { name: 'Groups' });
const pageLinks = (page: Page) => page.getByRole('navigation', { name: 'Pages' });
const current = (within: Locator) => within.locator('[aria-current]');

// The design numbers on the wall, read from where its links go
const shown = (page: Page) =>
  wall(page)
    .getByRole('link')
    .evaluateAll((all) =>
      all.map((link) => Number(link.getAttribute('href')?.match(/cake-(\d+)\/$/)?.[1])),
    );

async function boxes(all: Locator) {
  return Promise.all(
    (await all.all()).map(async (each) => {
      const box = await each.boundingBox();
      if (!box) throw new Error('something is not shown');
      return box;
    }),
  );
}

// GAL-1 and GAL-2. Nothing here needs a script, so all of it runs without
test.describe('without JavaScript', () => {
  test.use({ javaScriptEnabled: false });

  test('Next goes through every cake once, 12 a page', async ({ page }) => {
    await page.goto('/');
    await page
      .getByRole('navigation', { name: 'Main' })
      .getByRole('link', { name: 'Gallery' })
      .click();

    const seen: number[][] = [];
    for (const path of ['/gallery/', '/gallery/2/', '/gallery/3/']) {
      await expect(page).toHaveURL(path);
      await expect(current(pageLinks(page))).toHaveText(String(seen.length + 1));
      await expect(current(pageLinks(page))).toHaveAttribute('aria-current', 'page');
      await expect(pageLinks(page).getByRole('link', { name: /^\d+$/ })).toHaveText([
        '1',
        '2',
        '3',
      ]);
      seen.push(await shown(page));
      const next = pageLinks(page).getByRole('link', { name: 'Next page' });
      if (path === '/gallery/3/') await expect(next).toHaveCount(0);
      else await next.click();
    }
    expect(seen.map((cakes) => cakes.length)).toEqual([12, 12, 3]);
    expect(seen.flat()).toEqual(groups.All.cakes);

    await pageLinks(page).getByRole('link', { name: 'Previous page' }).click();
    await expect(page).toHaveURL('/gallery/2/');
    await pageLinks(page).getByRole('link', { name: '1', exact: true }).click();
    await expect(page).toHaveURL('/gallery/');
    await expect(
      pageLinks(page).getByRole('link', { name: 'Previous page' }),
    ).toHaveCount(0);
  });

  test('a group keeps its place from page to page', async ({ page }) => {
    await page.goto('/gallery/3/');
    await groupLinks(page).getByRole('link', { name: 'Fruit' }).click();

    await expect(page).toHaveURL('/gallery/fruit/');
    const first = await shown(page);
    await pageLinks(page).getByRole('link', { name: 'Next page' }).click();
    await expect(page).toHaveURL('/gallery/fruit/2/');
    await expect(page).toHaveTitle('Gallery: Fruit, page 2 | Rose & Steam');
    await expect(current(groupLinks(page))).toHaveText('Fruit');
    await expect(current(pageLinks(page))).toHaveText('2');
    const second = await shown(page);
    expect([first.length, second.length]).toEqual([12, 3]);
    expect([...first, ...second]).toEqual(groups.Fruit.cakes);

    await pageLinks(page).getByRole('link', { name: 'Previous page' }).click();
    await expect(page).toHaveURL('/gallery/fruit/');
    await groupLinks(page).getByRole('link', { name: 'All' }).click();
    await expect(page).toHaveURL('/gallery/');
  });

  test('each group shows its own cakes, one group at a time', async ({ page }) => {
    await page.goto('/gallery/');
    await expect(groupLinks(page).getByRole('link')).toHaveText(Object.keys(groups));

    for (const [name, { path, cakes }] of Object.entries(groups)) {
      await groupLinks(page).getByRole('link', { name }).click();

      await expect(page).toHaveURL(path);
      expect(await shown(page), name).toEqual(cakes.slice(0, 12));
      await expect(page.getByRole('heading', { level: 1 })).toHaveText(
        name === 'All' ? 'Gallery' : `Gallery: ${name}`,
      );
      // Marked for a screen reader, and by more than its colour
      await expect(current(groupLinks(page))).toHaveText(name);
      await expect(current(groupLinks(page))).toHaveAttribute('aria-current', 'true');
      await expect(current(groupLinks(page))).toHaveCSS('color', pink);
      await expect(current(groupLinks(page))).toHaveCSS(
        'text-decoration-line',
        'underline',
      );
      // The rest fit on one page, so there is nothing to choose
      if (cakes.length <= 12) await expect(pageLinks(page)).toHaveCount(0);
    }
  });

  test('a photo opens the page of its own cake', async ({ page }) => {
    await page.goto('/gallery/');
    await page
      .getByRole('link', {
        name: 'Placeholder drawing of a white cake topped with berries',
      })
      .click();

    await expect(page).toHaveURL('/gallery/cake-1/');
    await expect(page.getByRole('main')).toContainText(
      'A round white cake with berries on top.',
    );
    await expect(page.getByRole('link', { name: 'Previous cake' })).toHaveCount(0);
    // Whole-gallery order, not the next one of its group
    await page.getByRole('link', { name: 'Next cake' }).click();
    await expect(page).toHaveURL('/gallery/cake-2/');
    await page.getByRole('link', { name: 'Previous cake' }).click();
    await expect(page).toHaveURL('/gallery/cake-1/');

    await page.goto('/gallery/cake-27/');
    await expect(page.getByRole('link', { name: 'Next cake' })).toHaveCount(0);
  });

  test('a cake links to more from each of its groups', async ({ page }) => {
    await page.goto('/gallery/cake-5/');
    const more = page.getByRole('navigation', { name: 'More cakes in' });

    await expect(more.getByRole('link')).toHaveText(['Flowers', 'Tiered']);
    await more.getByRole('link', { name: 'Tiered' }).click();
    await expect(page).toHaveURL('/gallery/tiered/');
  });

  test('home leads to the gallery and to its next three cakes', async ({ page }) => {
    const band = page.getByRole('region', { name: 'Custom cakes' });
    await page.goto('/');

    const cakes = band.getByRole('listitem').getByRole('link');
    await expect(cakes).toHaveCount(3);
    for (const [i, path] of [2, 3, 4].map((no) => `/gallery/cake-${no}/`).entries()) {
      await cakes.nth(i).click();
      await expect(page).toHaveURL(path);
      await page.goto('/');
    }
    await band.getByRole('link', { name: 'See the gallery' }).click();
    await expect(page).toHaveURL('/gallery/');
  });
});

// The words themselves, not the room around them
const wordsOf = (all: Locator) =>
  all.evaluateAll((elements) =>
    elements.map((element) => {
      const range = document.createRange();
      range.selectNodeContents(element);
      const { left, right, top } = range.getBoundingClientRect();
      return { left, right, top };
    }),
  );

test('the gaps between the group links are even, and All starts under the heading', async ({
  page,
}) => {
  const browser = await page.context().newCDPSession(page);
  await browser.send('Page.enable');
  for (const [width, standard] of [
    [1280, 16],
    [375, 16],
    [320, 16],
    [1280, 32],
    [320, 32],
  ] as const) {
    await browser.send('Page.setFontSizes', { fontSizes: { standard } });
    await page.setViewportSize({ width, height: 800 });
    for (const path of ['/gallery/', '/gallery/fruit/']) {
      await page.goto(path);
      await page.evaluate(() => document.fonts.ready);
      const label = `${path} at ${width} px, ${standard} px text`;

      const words = await wordsOf(groupLinks(page).getByRole('link'));
      expect(words, label).toHaveLength(6);
      const gaps = words.flatMap((word, i) => {
        const before = words[i - 1];
        // A link that starts a new line has no gap before it
        return before && before.top === word.top ? [word.left - before.right] : [];
      });
      if (width === 1280) expect(gaps, label).toHaveLength(5);
      for (const gap of gaps) {
        expect(gap, label).toBeGreaterThanOrEqual(standard);
        expect(Math.abs(gap - (gaps[0] ?? 0)), label).toBeLessThan(1);
      }

      const [heading] = await wordsOf(page.getByRole('heading', { level: 1 }));
      expect(Math.abs((words[0]?.left ?? 0) - (heading?.left ?? 99)), label).toBeLessThan(
        1,
      );
      for (const link of await boxes(groupLinks(page).getByRole('link'))) {
        expect(link.width, label).toBeGreaterThanOrEqual(44);
        expect(link.height, label).toBeGreaterThanOrEqual(44);
        expect(link.x, label).toBeGreaterThanOrEqual(0);
        expect(link.x + link.width, label).toBeLessThanOrEqual(width);
      }
    }
  }
});

test('the main menu shows which part of the site this is', async ({ page }) => {
  const menu = current(page.getByRole('navigation', { name: 'Main' }));
  await page.goto('/gallery/');
  await expect(menu).toHaveText('Gallery');
  await expect(menu).toHaveAttribute('aria-current', 'page');

  // Inside the gallery, but not on the page the link opens
  for (const path of ['/gallery/2/', '/gallery/fruit/', '/gallery/cake-3/']) {
    await page.goto(path);
    await expect(menu, path).toHaveText('Gallery');
    await expect(menu, path).toHaveAttribute('aria-current', 'true');
  }
});

test('the wall runs edge to edge: three across, then two, then one', async ({ page }) => {
  for (const [width, across] of [
    [1280, 3],
    [768, 2],
    [375, 1],
  ] as const) {
    await page.setViewportSize({ width, height: 800 });
    await page.goto('/gallery/');
    const frames = await boxes(wall(page).locator('img'));
    const label = `${width} px`;

    expect(frames, label).toHaveLength(12);
    const row = frames.filter((frame) => frame.y === frames[0]?.y);
    expect(row, label).toHaveLength(across);
    expect(row[0]?.x, label).toBe(0);
    const last = row.at(-1);
    expect((last?.x ?? 0) + (last?.width ?? 0), label).toBeCloseTo(width, 0);
    // Thin gaps, the same both ways
    const below = frames[across];
    const gap = (below?.y ?? 0) - (frames[0]?.y ?? 0) - (frames[0]?.height ?? 0);
    expect(gap, label).toBeGreaterThan(0);
    expect(gap, label).toBeLessThanOrEqual(8);
    if (row[1] && row[0]) {
      expect(row[1].x - row[0].x - row[0].width, label).toBeCloseTo(gap, 0);
    }
    // Tall frames, so a tall cake fits
    for (const { width: wide, height } of frames) {
      expect(height / wide, label).toBeCloseTo(5 / 4, 1);
    }
  }
});

test('nothing is printed on the wall, and each link is named by its photo', async ({
  page,
}) => {
  for (const path of ['/gallery/', '/gallery/2/', '/gallery/3/']) {
    await page.goto(path);

    expect((await wall(page).innerText()).trim(), path).toBe('');
    const names = await wall(page)
      .locator('img')
      .evaluateAll((all) => all.map((image) => image.getAttribute('alt') ?? ''));
    for (const name of names) {
      expect(name).toMatch(/^Placeholder drawing of .{10}/);
      await expect(wall(page).getByRole('link', { name, exact: true })).toHaveCount(1);
    }
    // No prices or design numbers anywhere in the main part
    const text = await page.getByRole('main').innerText();
    expect(text.replace(/^[1-3]$/gm, ''), path).not.toMatch(/\d|£/);
  }
});

test('the focus outline shows on a photo, even at the edge of the screen', async ({
  page,
}) => {
  await page.goto('/gallery/');
  const link = wall(page).getByRole('link').first();
  await link.focus();
  await page.keyboard.press('Shift+Tab');
  await page.keyboard.press('Tab');

  await expect(link).toBeFocused();
  // Drawn inside the photo, as there is no room around it
  const offset = await link.evaluate((element) =>
    parseFloat(getComputedStyle(element).outlineOffset),
  );
  expect(offset).toBeLessThan(0);

  // A mouse shows the same frame, without the focus
  const frame = () =>
    link.evaluate((element) => {
      const own = getComputedStyle(element);
      const inner = getComputedStyle(element, '::after');
      return [own.outline, own.outlineOffset, inner.content, inner.border, inner.inset];
    });
  const focused = await frame();
  await link.blur();
  expect(await frame()).not.toEqual(focused);
  await link.hover();
  expect(await frame()).toEqual(focused);
});

test('a cake page has one large photo, with its words beside it or below', async ({
  page,
}) => {
  for (const width of [1280, 375]) {
    await page.setViewportSize({ width, height: 800 });
    await page.goto('/gallery/cake-5/');
    const main = page.getByRole('main');

    await expect(main.locator('img')).toHaveCount(1);
    const [photo] = await boxes(main.locator('img'));
    const [words] = await boxes(page.getByRole('heading', { level: 1 }));
    if (!photo || !words) throw new Error('part of the page is missing');
    if (width === 1280) {
      expect(photo.width).toBeGreaterThanOrEqual(600);
      expect(words.x).toBeGreaterThanOrEqual(photo.x + photo.width);
    } else {
      expect(photo.width).toBeGreaterThanOrEqual(width - 60);
      expect(words.y).toBeGreaterThanOrEqual(photo.y + photo.height);
    }
    // All of the photo, not a part of it
    const natural = await main
      .locator('img')
      .evaluate((image: HTMLImageElement) => image.naturalWidth / image.naturalHeight);
    expect(photo.width / photo.height).toBeCloseTo(natural, 1);
    for (const link of await boxes(main.getByRole('link'))) {
      expect(link.height).toBeGreaterThanOrEqual(44);
    }
  }
});

// The build tests show that fewer cakes make fewer photos. Taking some out here
// shows that no room is kept for them
test("home's row of cakes fills its width, however many there are", async ({ page }) => {
  for (const width of [1280, 375]) {
    await page.setViewportSize({ width, height: 800 });
    await page.goto('/');
    const row = page.locator('.band ul');
    for (const count of [3, 2, 1]) {
      const label = `${count} at ${width} px`;
      const [whole] = await boxes(row);
      const photos = await boxes(row.locator('img'));
      const last = photos.at(-1);
      if (!whole || !photos[0] || !last) throw new Error('part of the row is missing');

      expect(photos, label).toHaveLength(count);
      expect(new Set(photos.map((photo) => photo.y)).size, label).toBe(1);
      const inner = await row.evaluate((element) => {
        const { paddingLeft, paddingRight } = getComputedStyle(element);
        return [parseFloat(paddingLeft), parseFloat(paddingRight)];
      });
      expect(photos[0].x, label).toBeCloseTo(whole.x + (inner[0] ?? 0), 0);
      expect(last.x + last.width, label).toBeCloseTo(
        whole.x + whole.width - (inner[1] ?? 0),
        0,
      );
      await row
        .getByRole('listitem')
        .last()
        .evaluate((item) => item.remove());
    }
  }
});

// Set among the page's own words, so they must not look like plain text
test('links to another page or cake are underlined', async ({ page }) => {
  for (const [path, names] of [
    ['/gallery/2/', ['Previous page', 'Next page']],
    ['/gallery/cake-5/', ['Previous cake', 'Next cake', 'Flowers', 'Tiered']],
    ['/', ['See the gallery']],
  ] as const) {
    await page.goto(path);
    for (const name of names) {
      await expect(
        page.getByRole('main').getByRole('link', { name }).last(),
        name,
      ).toHaveCSS('text-decoration-line', 'underline');
    }
  }
});

test('addresses that are not in the gallery are not found', async ({ request }) => {
  for (const path of ['/gallery/4/', '/gallery/fruit/3/', '/gallery/cake-28/']) {
    expect((await request.get(path)).status(), path).toBe(404);
  }
});
