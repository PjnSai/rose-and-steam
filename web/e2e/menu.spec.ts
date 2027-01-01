// The menu page, as a visitor sees it
import { expect, type Locator, type Page } from '@playwright/test';
import { test } from './site';

const pink = 'rgb(214, 0, 108)';
const deepPink = 'rgb(168, 0, 84)';
const blue = 'rgb(227, 242, 249)';
const clear = 'rgba(0, 0, 0, 0)';
const updated = 'Updated 22 Dec 2026, 9am';

type Item = [
  number: string,
  english: string,
  chinese: string,
  pack: string,
  price: string,
  allergens: string,
];

// Numbers, names, packs and prices copied by hand from the leaflet notes, and
// the made-up allergens from the sample data
const usual = 'gluten, eggs, milk';
const withSesame = 'gluten, eggs, milk, sesame';
const meaty = 'gluten, eggs, milk, sesame, soya';
const steamedMeat = 'gluten, sesame, soya';

const baked: Item[] = [
  [
    '1',
    'Sausage Cheese Bun',
    '芝士腸餐包',
    'Pack of 2',
    '£4.00',
    'gluten, eggs, milk, soya',
  ],
  ['2', 'Roast Pork Bun', '叉燒餐包', 'Pack of 2', '£4.00', meaty],
  ['2A', 'Mini Roast Pork Crispy Top Bun', '迷你菠蘿叉燒包', 'Pack of 5', '£5.50', meaty],
  [
    '3',
    'Double Sausage Bun',
    '腸仔餐包',
    'Pack of 2',
    '£4.00',
    'gluten, eggs, milk, soya',
  ],
  [
    '4',
    'Curry Chicken Bun',
    '咖喱雞包',
    'Pack of 2',
    '£4.00',
    'gluten, eggs, milk, mustard',
  ],
  ['5', 'Coconut Bun', '椰絲餐包', 'Pack of 2', '£3.60', usual],
  ['6', 'Red Bean Paste Bun', '豆沙包', 'Pack of 2', '£3.60', withSesame],
  ['7', 'Coconut Cream Bun', '奶油椰絲包', 'Pack of 2', '£3.60', usual],
  ['8', 'Crispy Top Bun', '菠蘿包', 'Pack of 2', '£3.50', usual],
  ['9', 'Cocktail Bun', '雞尾包', 'Pack of 2', '£3.60', withSesame],
  ['10', 'Egg Tart', '蛋撻', 'Box of 4', '£5.20', usual],
  ['11', 'Sweet Heart Cake', '老婆餅', 'Box of 4', '£4.20', 'gluten, eggs, sesame'],
  [
    '12',
    'Smile Puff (lotus seed paste)',
    '笑口酥',
    'Box of 4',
    '£4.20',
    'gluten, eggs, sesame',
  ],
  ['13', 'Barbecue Pork Puffs', '叉燒酥', 'Box of 2', '£4.00', meaty],
  [
    '14',
    'Curry Chicken Puff',
    '咖喱雞酥',
    'Box of 2',
    '£4.00',
    'gluten, eggs, milk, mustard',
  ],
  ['15', 'Mini Custard Crispy Top Bun', '迷你菠蘿奶王包', 'Pack of 5', '£4.80', usual],
  ['16', 'Mini Custard Bun', '迷你奶王包', 'Pack of 5', '£4.50', usual],
  ['17', 'You Tiao', '油條', 'Each', '£2.20', 'not known'],
  ['18', 'Meat Floss Bread Roll', '香蔥肉鬆麵包卷', 'Pack of 2', '£5.50', meaty],
];

const steamed: Item[] = [
  [
    '20',
    'Large Steamed Bun (pork, fungus, mushroom, egg, Chinese sausage)',
    '大包',
    'Pack of 2',
    '£4.00',
    'gluten, eggs, sesame, soya',
  ],
  [
    '21',
    'Steamed Pork with Chinese Mushroom Bun',
    '豬肉木耳冬菇蒸包',
    'Pack of 4',
    '£5.00',
    steamedMeat,
  ],
  [
    '22',
    'Steamed Vegetarian Bun (fungus, Chinese mushroom, vermicelli, carrot, onion)',
    '素菜包',
    'Pack of 4',
    '£4.60',
    steamedMeat,
  ],
  [
    '23',
    'Steamed Special Bun (prawn, pork, vegetables)',
    '菜肉包',
    'Pack of 4',
    '£5.00',
    'gluten, crustaceans, sesame, soya',
  ],
  ['24', 'Steamed Chicken Bun', '雞肉包', 'Pack of 4', '£5.00', steamedMeat],
  ['25', 'Black Sesame Bun', '黑芝麻包', 'Pack of 5', '£4.50', 'gluten, sesame'],
  ['26', 'Steamed Roast Pork Bun', '叉燒蒸包', 'Pack of 4', '£5.00', steamedMeat],
  ['27', 'Steamed Chinese Sausage Bun', '臘腸蒸包', 'Pack of 2', '£3.60', 'not known'],
  ['28', 'Plain Steamed Bun', '饅頭', 'Pack of 6', '£3.00', 'gluten'],
  ['29', 'Steamed Custard Bun', '奶黃蒸包', 'Pack of 5', '£4.50', usual],
  ['30', 'Steamed Red Bean Paste Bun', '豆沙蒸包', 'Pack of 5', '£4.50', 'gluten'],
  ['31', 'Steamed Lotus Seed Paste Bun', '蓮蓉蒸包', 'Pack of 5', '£4.50', 'gluten'],
  ['32', 'Steamed Glutinous Rice Roll', '糯米卷', 'Pack of 4', '£5.00', 'not known'],
];

const cakes: Item[] = [
  ['38', 'Soft Sponge Cake', '紙杯蛋糕', 'Pack of 2', '£2.80', usual],
  ['41', 'Cup Cake', '奶油紙杯蛋糕', 'Box of 6', '£2.30 each, £13.80 a box', usual],
  ['44', 'Swiss Roll', '瑞士卷', 'Each', 'From £7.00', usual],
];

const sections = [
  { name: 'Baked buns 餐包類', items: baked },
  { name: 'Steamed buns 蒸包類', items: steamed },
  { name: 'Cakes', items: cakes },
];

// The sample data's stock that isn't simply "in"
const stock: Record<string, string> = {
  '2A': 'Only 3 left',
  '11': 'Sold out',
  '22': 'Back on Monday 28 December',
};

const rowsIn = (page: Page, section: string) =>
  page.getByRole('region', { name: section, exact: true }).locator('.price-list > li');

const row = (page: Page, number: string) =>
  page
    .locator('.price-list > li')
    .filter({ has: page.locator('.number').getByText(number, { exact: true }) });

const exactly = (within: Locator, text: string) =>
  within.getByText(text, { exact: true });

test.describe('without JavaScript', () => {
  test.use({ javaScriptEnabled: false });

  test('the menu shows every item with all its details', async ({ page }) => {
    await page.goto('/menu/');

    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Menu');
    await expect(page.getByRole('heading', { level: 2 })).toHaveText(
      sections.map((section) => section.name),
    );
    for (const { name, items } of sections) {
      const rows = rowsIn(page, name);
      await expect(rows).toHaveCount(items.length);
      for (const [
        i,
        [number, english, chinese, pack, price, allergens],
      ] of items.entries()) {
        const item = rows.nth(i);
        for (const text of [
          number,
          english,
          chinese,
          pack,
          price,
          stock[number] ?? 'In stock',
          updated,
          `Allergens: ${allergens}`,
        ]) {
          await expect(exactly(item, text).first(), `${number}: ${text}`).toBeVisible();
        }
        await expect(exactly(item, chinese)).toHaveAttribute('lang', 'zh-Hant');
      }
    }
  });

  test('an item with several prices lists each one', async ({ page }) => {
    await page.goto('/menu/');

    const variants: [string, string, string][] = [
      ['Vanilla', '原味', '£7.00'],
      ['Mango', '芒果味', '£7.00'],
      ['Coffee', '咖啡味', '£7.00'],
      ['Strawberry', '草莓味', '£7.00'],
      ['Pandan', '香蘭葉味', '£7.00'],
      ['Chestnut', '栗子味', '£8.00'],
      ['Durian', '榴蓮味', '£10.00'],
    ];
    const listed = row(page, '44').getByRole('listitem');
    await expect(listed).toHaveCount(variants.length);
    for (const [i, [english, chinese, price]] of variants.entries()) {
      await expect(listed.nth(i)).toBeVisible();
      await expect(listed.nth(i)).toContainText(
        new RegExp(`${english}\\s*${chinese}\\s*${price.replace('.', '\\.')}`),
      );
      await expect(listed.nth(i).getByText(chinese)).toHaveAttribute('lang', 'zh-Hant');
    }
    // Cup cakes and the rest have one price, so no list
    await expect(row(page, '41').getByRole('listitem')).toHaveCount(0);
  });
});

test('the menu is in the main menu, marked as the current page', async ({ page }) => {
  await page.goto('/');
  const menu = page.getByRole('navigation', { name: 'Main' });
  await expect(menu.getByRole('link')).toHaveText(['Home', 'Menu', 'Gallery', 'Contact']);
  await menu.getByRole('link', { name: 'Menu' }).click();

  await expect(page).toHaveURL('/menu/');
  await expect(page).toHaveTitle('Menu | Rose & Steam');
  await expect(menu.locator('[aria-current="page"]')).toHaveText('Menu');
});

test('the menu says its allergens are made-up examples', async ({ page }) => {
  await page.goto('/menu/');

  const main = page.getByRole('main');
  await expect(main).toContainText(
    'Allergens shown here are examples made up for the demo',
  );
  await main.getByRole('link', { name: 'About allergens' }).click();
  await expect(page).toHaveURL('/allergens/');
});

test('steamed buns are on pale blue, with the darker pink', async ({ page }) => {
  await page.goto('/menu/');

  // Each part, with its first item's number and Chinese name
  for (const [name, number, chinese, background, accent] of [
    ['Baked buns 餐包類', '1', '芝士腸餐包', clear, pink],
    ['Steamed buns 蒸包類', '20', '大包', blue, deepPink],
    ['Cakes', '38', '紙杯蛋糕', clear, pink],
  ] as const) {
    const section = page.getByRole('region', { name, exact: true });
    await expect(section, name).toHaveCSS('background-color', background);
    const first = rowsIn(page, name).first();
    for (const text of [number, chinese, 'In stock']) {
      await expect(exactly(first, text), `${name}: ${text}`).toHaveCSS('color', accent);
    }
    for (const heading of await section.locator('h2 [lang="zh-Hant"]').all()) {
      await expect(heading, name).toHaveCSS('color', accent);
    }
  }
});

test('what can not be had is boxed, so colour is not the only sign', async ({ page }) => {
  await page.goto('/menu/');

  for (const [number, label, border] of [
    ['1', 'In stock', 'none'],
    ['2A', 'Only 3 left', 'none'],
    ['11', 'Sold out', 'solid'],
    ['22', 'Back on Monday 28 December', 'solid'],
  ] as const) {
    await expect(exactly(row(page, number), label), label).toHaveCSS(
      'border-top-style',
      border,
    );
  }
});

test('each row has a small photo, and nothing stands empty', async ({ page }) => {
  await page.setViewportSize({ width: 1280, height: 800 });
  await page.goto('/menu/');

  await expect(page.locator('.price-list > li')).toHaveCount(35);
  await expect(page.locator('.price-list > li > img')).toHaveCount(35);
  // A script tag is never drawn, so it can't leave a gap. A box of pictures
  // isn't empty
  const empty = await page
    .getByRole('main')
    .locator('*:not(br, script, img)')
    .evaluateAll((all) =>
      all
        .filter(
          (element) => !element.textContent?.trim() && !element.querySelector('img'),
        )
        .map((element) => element.outerHTML.slice(0, 80)),
    );
  expect(empty).toEqual([]);

  // Number, photo, names, each following straight on
  for (const item of await page.locator('.price-list > li').all()) {
    const number = await item.locator('.number').boundingBox();
    const photo = await item.locator('img').boundingBox();
    const names = await item.locator('.names').boundingBox();
    if (!number || !photo || !names) throw new Error('part of a row is missing');
    expect(photo.width).toBeLessThanOrEqual(80);
    expect(photo.width).toBeGreaterThanOrEqual(56);
    expect(photo.x - (number.x + number.width)).toBeLessThanOrEqual(17);
    expect(names.x - (photo.x + photo.width)).toBeLessThanOrEqual(17);
  }
});

// Real rows with no photo are built in tests/pages-data.test.ts
test('a row without a photo leaves no room for one', async ({ page }) => {
  for (const width of [1280, 375]) {
    await page.setViewportSize({ width, height: 800 });
    await page.goto('/menu/');
    const item = row(page, '1');
    await item.locator('img').evaluate((photo) => photo.remove());

    const number = await item.locator('.number').boundingBox();
    const names = await item.locator('.names').boundingBox();
    if (!number || !names) throw new Error('part of a row is missing');
    expect(names.x - (number.x + number.width), `${width} px`).toBeLessThanOrEqual(17);
  }
});

const boxes = async (of: Locator) =>
  Promise.all(
    (await of.all()).map(async (each) => {
      const found = await each.boundingBox();
      if (!found) throw new Error('something is not shown');
      return found;
    }),
  );

test('three photos run across the top, above the list', async ({ page }) => {
  for (const width of [1280, 320]) {
    await page.setViewportSize({ width, height: 800 });
    await page.goto('/menu/');

    const photos = page.locator('.strip img');
    await expect(photos).toHaveCount(3);
    const [first, second, third] = await boxes(photos);
    const list = await page.locator('.board').boundingBox();
    if (!first || !second || !third || !list) throw new Error('something is missing');

    expect(new Set([first.y, second.y, third.y]).size, `${width} px`).toBe(1);
    expect(second.x).toBeGreaterThan(first.x + first.width);
    expect(third.x).toBeGreaterThan(second.x + second.width);
    expect(first.y + first.height).toBeLessThan(list.y);
  }
});

// Fewer than three happens when fewer popular items have a photo
test('with fewer photos at the top, they fill the row', async ({ page }) => {
  await page.setViewportSize({ width: 1280, height: 800 });
  await page.goto('/menu/');

  const photos = page.locator('.strip img');
  const [first, , third] = await boxes(photos);
  if (!first || !third) throw new Error('a photo is missing');
  const across = third.x + third.width - first.x;

  for (const left of [2, 1]) {
    await photos.last().evaluate((photo) => photo.remove());
    const now = await boxes(photos);
    expect(now).toHaveLength(left);
    const end = now.at(-1);
    if (!end || !now[0]) throw new Error('a photo is missing');
    expect(end.x + end.width - now[0].x, `${left} left`).toBeCloseTo(across, 0);
  }
});

test('baked and steamed sit side by side when there is room', async ({ page }) => {
  const at = async (name: string) => {
    const found = await page.getByRole('region', { name, exact: true }).boundingBox();
    if (!found) throw new Error(`${name} is not shown`);
    return found;
  };

  await page.setViewportSize({ width: 1280, height: 800 });
  await page.goto('/menu/');
  let baked = await at('Baked buns 餐包類');
  let steamed = await at('Steamed buns 蒸包類');
  let cake = await at('Cakes');
  expect(steamed.y).toBeLessThan(baked.y + 100);
  expect(steamed.x).toBeGreaterThanOrEqual(baked.x + baked.width);
  // Cakes go under the steamed buns, which are the shorter list
  expect(cake.x).toBeGreaterThanOrEqual(baked.x + baked.width);
  expect(cake.y).toBeGreaterThanOrEqual(steamed.y + steamed.height);

  await page.setViewportSize({ width: 375, height: 700 });
  await page.goto('/menu/');
  baked = await at('Baked buns 餐包類');
  steamed = await at('Steamed buns 蒸包類');
  cake = await at('Cakes');
  expect(steamed.y).toBeGreaterThanOrEqual(baked.y + baked.height);
  expect(cake.y).toBeGreaterThanOrEqual(steamed.y + steamed.height);
});

test('a filter leaves no empty column', async ({ page }) => {
  await page.setViewportSize({ width: 1280, height: 800 });
  await page.goto('/menu/');

  for (const [button, name] of [
    ['Baked buns', 'Baked buns 餐包類'],
    ['Steamed buns', 'Steamed buns 蒸包類'],
    ['Cakes', 'Cakes'],
  ] as const) {
    await page.getByRole('button', { name: button, exact: true }).click();
    const shown = await page.getByRole('region', { name, exact: true }).boundingBox();
    expect(shown?.width, button).toBeGreaterThanOrEqual(1050);
  }
});

test('the menu asks visitors to check about allergies, with a link to contact', async ({
  page,
}) => {
  await page.goto('/menu/');

  const main = page.getByRole('main');
  await expect(main).toContainText('If you have an allergy, ask us before you order');
  await main.getByRole('link', { name: 'ask us before you order' }).click();
  await expect(page).toHaveURL('/contact/');
});

// Which fonts the browser really drew each piece of Chinese with
async function fontsOfChinese(page: Page) {
  const browser = await page.context().newCDPSession(page);
  await browser.send('DOM.enable');
  await browser.send('CSS.enable');
  const { root } = await browser.send('DOM.getDocument', { depth: -1 });
  const { nodeIds } = await browser.send('DOM.querySelectorAll', {
    nodeId: root.nodeId,
    selector: '[lang="zh-Hant"]',
  });
  const drawn = [];
  for (const nodeId of nodeIds) {
    const { fonts } = await browser.send('CSS.getPlatformFontsForNode', { nodeId });
    drawn.push(
      fonts.map(({ familyName, isCustomFont, glyphCount }) => ({
        familyName,
        isCustomFont,
        glyphCount,
      })),
    );
  }
  return drawn;
}

for (const path of ['/menu/', '/']) {
  test(`every Chinese character on ${path} is drawn in our own font`, async ({
    page,
  }) => {
    const sizes: number[] = [];
    page.on('response', async (response) => {
      if (response.url().endsWith('/fonts/chinese.woff2')) {
        sizes.push((await response.body()).length);
      }
    });
    await page.goto(path);
    await page.evaluate(() => document.fonts.ready);

    const written = await page.locator('[lang="zh-Hant"]').allTextContents();
    expect(written.length).toBeGreaterThan(0);
    expect(await fontsOfChinese(page)).toEqual(
      written.map((text) => [
        {
          familyName: expect.stringMatching(/LXGW WenKai TC/),
          isCustomFont: true,
          glyphCount: [...text.trim()].length,
        },
      ]),
    );
    // One small file, not the whole font
    await expect.poll(() => sizes.length).toBe(1);
    expect(sizes[0]).toBeLessThan(60_000);
  });
}

// The longest price on the menu, and two that must stay as they were
test('the box total fits its row, and only cup cakes have one', async ({ page }) => {
  for (const width of [1280, 1000, 375, 320]) {
    await page.setViewportSize({ width, height: 800 });
    await page.goto('/menu/');
    await page.evaluate(() => document.fonts.ready);
    const price = row(page, '41').locator('.price');
    const label = `${width} px`;

    await expect(price, label).toHaveText('£2.30 each, £13.80 a box');
    const whole = await row(page, '41').boundingBox();
    const words = await price.evaluate((element) => {
      const range = document.createRange();
      range.selectNodeContents(element);
      const { left, right } = range.getBoundingClientRect();
      // Where each line starts, as text
      const text = element.firstChild as Text;
      const lines: string[] = [];
      let top = NaN;
      for (let i = 0; i < text.length; i++) {
        range.setStart(text, i);
        range.setEnd(text, i + 1);
        const box = range.getBoundingClientRect();
        if (box.width && box.top !== top) {
          lines.push('');
          top = box.top;
        }
        lines[lines.length - 1] += text.data[i] ?? '';
      }
      return { left, right, lines: lines.map((line) => line.trim()) };
    });
    if (!whole) throw new Error('cup cakes are not shown');
    expect(words.left, label).toBeGreaterThanOrEqual(whole.x);
    expect(words.right, label).toBeLessThanOrEqual(whole.x + whole.width + 0.5);
    // If it needs two lines, each has one whole price
    expect(
      [['£2.30 each, £13.80 a box'], ['£2.30 each,', '£13.80 a box']],
      label,
    ).toContainEqual(words.lines);

    await expect(row(page, '17').locator('.price'), label).toHaveText('£2.20');
    await expect(row(page, '44').locator('.price'), label).toHaveText('From £7.00');
    await expect(page.locator('.price', { hasText: 'a box' }), label).toHaveCount(1);
  }
});
