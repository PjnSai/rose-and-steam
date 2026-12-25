// The menu's filters, used as a visitor would use them
import { expect, type Page } from '@playwright/test';
import { accessibilityFailures, recordViolations, test } from './site';

// Every expected list below was worked out by hand from the sample data
const baked = [
  '1',
  '2',
  '2A',
  '3',
  '4',
  '5',
  '6',
  '7',
  '8',
  '9',
  '10',
  '11',
  '12',
  '13',
  '14',
  '15',
  '16',
  '17',
  '18',
];
const steamed = [
  '20',
  '21',
  '22',
  '23',
  '24',
  '25',
  '26',
  '27',
  '28',
  '29',
  '30',
  '31',
  '32',
];
const cakes = ['38', '41', '44'];
const everything = [...baked, ...steamed, ...cakes];
// You Tiao, the Chinese sausage bun and the glutinous rice roll
const notKnown = ['17', '27', '32'];

const allergens = [
  'Celery',
  'Gluten',
  'Crustaceans',
  'Eggs',
  'Fish',
  'Lupin',
  'Milk',
  'Molluscs',
  'Mustard',
  'Peanuts',
  'Sesame',
  'Soya',
  'Sulphites',
  'Tree nuts',
];
const types = ['All', 'Baked buns', 'Steamed buns', 'Cakes'];

const shown = (page: Page) => page.locator('.price-list .number:visible');
const typeButtons = (page: Page) =>
  page.getByRole('group', { name: 'Show' }).getByRole('button');
const allergenButtons = (page: Page) =>
  page.getByRole('group', { name: 'Leave out items that contain' }).getByRole('button');
const typeButton = (page: Page, name: string) =>
  typeButtons(page).and(page.getByRole('button', { name, exact: true }));
const allergenButton = (page: Page, name: string) =>
  allergenButtons(page).and(page.getByRole('button', { name, exact: true }));
const openAllergens = (page: Page) => page.getByText('Leave out allergens').click();

async function openMenu(page: Page) {
  await page.goto('/menu/');
  await openAllergens(page);
}

test('the filters start with everything shown', async ({ page }) => {
  await openMenu(page);

  await expect(typeButtons(page)).toHaveText(types);
  await expect(allergenButtons(page)).toHaveText(allergens);
  await expect(typeButton(page, 'All')).toHaveAttribute('aria-pressed', 'true');
  for (const name of allergens) {
    await expect(allergenButton(page, name)).toHaveAttribute('aria-pressed', 'false');
  }
  await expect(shown(page)).toHaveText(everything);
  await expect(page.getByRole('status')).toHaveText('Showing all 35 items.');
});

const cases: [type: string, leaveOut: string[], expected: string[]][] = [
  ['Baked buns', [], baked],
  ['Steamed buns', [], steamed],
  ['Cakes', [], cakes],
  [
    'All',
    ['Milk'],
    ['11', '12', '20', '21', '22', '23', '24', '25', '26', '28', '30', '31'],
  ],
  ['All', ['Eggs'], ['21', '22', '23', '24', '25', '26', '28', '30', '31']],
  // Nothing has celery, so only the three that are not known go
  ['All', ['Celery'], everything.filter((number) => !notKnown.includes(number))],
  // Everything that has been entered has gluten
  ['All', ['Gluten'], []],
  [
    'All',
    ['Sesame', 'Soya'],
    ['4', '5', '7', '8', '10', '14', '15', '16', '28', '29', '30', '31', ...cakes],
  ],
  ['Steamed buns', ['Eggs', 'Soya'], ['25', '28', '30', '31']],
  ['Cakes', ['Milk'], []],
  ['Cakes', ['Peanuts'], cakes],
];

test('each filter shows the items worked out by hand', async ({ page }) => {
  for (const [type, leaveOut, expected] of cases) {
    const chosen = `${type}, without ${leaveOut.join(' and ') || 'nothing'}`;
    await openMenu(page);
    await typeButton(page, type).click();
    for (const name of leaveOut) await allergenButton(page, name).click();

    await expect(shown(page), chosen).toHaveText(expected);
  }
});

test('items not known never show with any one allergen left out', async ({ page }) => {
  await openMenu(page);

  for (const type of types) {
    await typeButton(page, type).click();
    for (const name of allergens) {
      await allergenButton(page, name).click();
      for (const number of notKnown) {
        await expect(
          shown(page).getByText(number, { exact: true }),
          `${type}, without ${name}`,
        ).toHaveCount(0);
      }
      await allergenButton(page, name).click();
    }
  }
});

test('nor with any two or all of them, or after taking one back off', async ({
  page,
}) => {
  await openMenu(page);

  // Presses the page's own buttons from inside it, as 500 rounds of real clicks
  // would take minutes
  const result = await page.evaluate((hidden) => {
    const all = (selector: string) => [
      ...document.querySelectorAll<HTMLButtonElement>(selector),
    ];
    const type = all('.filters [data-type]');
    const allergen = all('.filters [data-allergen]');
    const wrong: string[] = [];
    let tried = 0;
    const check = (what: string) => {
      tried++;
      for (const row of all('.price-list > li')) {
        const number = row.querySelector('.number')?.textContent?.trim() ?? '';
        if (hidden.includes(number) && row.checkVisibility()) {
          wrong.push(`${what}: ${number}`);
        }
      }
    };

    for (const t of type) {
      t.click();
      allergen.forEach((first, i) => {
        for (const second of allergen.slice(i + 1)) {
          const names = `${first.textContent} and ${second.textContent}`;
          first.click();
          second.click();
          check(`${t.textContent}, ${names}`);
          // The second is still left out
          first.click();
          check(`${t.textContent}, ${names}, first taken off`);
          second.click();
        }
      });
      allergen.forEach((button) => button.click());
      check(`${t.textContent}, all 14`);
      allergen.forEach((button) => button.click());
    }
    return { tried, wrong: wrong.slice(0, 5) };
  }, notKnown);

  // 4 types, 91 pairs checked twice each, and all 14 together
  expect(result).toEqual({ tried: 4 * (91 * 2 + 1), wrong: [] });
});

test('taking the allergens back off brings everything back', async ({ page }) => {
  await openMenu(page);

  await allergenButton(page, 'Milk').click();
  await allergenButton(page, 'Eggs').click();
  await allergenButton(page, 'Milk').click();
  await expect(shown(page)).toHaveText([
    '21',
    '22',
    '23',
    '24',
    '25',
    '26',
    '28',
    '30',
    '31',
  ]);
  await allergenButton(page, 'Eggs').click();

  await expect(shown(page)).toHaveText(everything);
});

test('one type at a time, and the parts with nothing left are hidden', async ({
  page,
}) => {
  await openMenu(page);
  const headings = page.locator('h2:visible');

  await typeButton(page, 'Steamed buns').click();
  await expect(headings).toHaveText(['Steamed buns 蒸包類']);
  await expect(typeButtons(page).and(page.locator('[aria-pressed="true"]'))).toHaveText([
    'Steamed buns',
  ]);

  await typeButton(page, 'All').click();
  await expect(headings).toHaveCount(3);
  await allergenButton(page, 'Gluten').click();
  await expect(headings).toHaveCount(0);
});

test('a line says what is shown, and why items are missing', async ({ page }) => {
  await openMenu(page);
  const status = page.getByRole('status');

  await typeButton(page, 'Cakes').click();
  await expect(status).toHaveText('Showing 3 of 35 items.');

  await typeButton(page, 'All').click();
  // Pressed out of order, named in the order of the buttons
  await allergenButton(page, 'Soya').click();
  await allergenButton(page, 'Sesame').click();
  await expect(status).toHaveText(
    'Showing 15 of 35 items. Leaving out anything with sesame or soya. ' +
      '3 items are hidden because their allergens are not known.',
  );

  // Only the unknown items of the chosen type are counted
  await typeButton(page, 'Baked buns').click();
  await expect(status).toContainText('1 item is hidden because its allergens');
  await typeButton(page, 'Cakes').click();
  await expect(status).not.toContainText('not known');

  // Every cake has milk
  await allergenButton(page, 'Milk').click();
  await expect(shown(page)).toHaveCount(0);
  await expect(status).toHaveText(
    'No items match. Leaving out anything with milk, sesame or soya. ' +
      'Choose fewer allergens to see more.',
  );
});

test('the filters work with a keyboard alone', async ({ page }) => {
  await page.goto('/menu/');

  await page.locator('summary').focus();
  await page.keyboard.press('Enter');
  await page.keyboard.press('Tab');
  await expect(allergenButton(page, 'Celery')).toBeFocused();
  await expect(allergenButton(page, 'Celery')).not.toHaveCSS('outline-style', 'none');
  await page.keyboard.press('Space');

  await expect(allergenButton(page, 'Celery')).toHaveAttribute('aria-pressed', 'true');
  await expect(shown(page)).toHaveCount(32);
});

test('coming back to the page, the buttons and the list agree', async ({ page }) => {
  await openMenu(page);
  await allergenButton(page, 'Milk').click();
  await page.getByRole('link', { name: 'About allergens' }).click();
  await page.waitForURL('/allergens/');
  await page.goBack();
  await page.waitForURL('/menu/');

  // The browser may keep the filter or start again, but must not show one thing
  // and do another
  // Found by its attribute, as the allergen buttons may be folded away again
  const milk = page.locator('[data-allergen="milk"]');
  const pressed = await milk.getAttribute('aria-pressed');
  await expect(shown(page)).toHaveCount(pressed === 'true' ? 12 : 35);
});

test('the filters fit a small screen and large text', async ({ page }) => {
  const browser = await page.context().newCDPSession(page);
  await browser.send('Page.enable');

  for (const textSize of [16, 32]) {
    await browser.send('Page.setFontSizes', { fontSizes: { standard: textSize } });
    await page.setViewportSize({ width: 320, height: 568 });
    await openMenu(page);
    await allergenButton(page, 'Tree nuts').click();
    await allergenButton(page, 'Milk').click();

    const width = await page.evaluate(() => document.documentElement.scrollWidth);
    expect(width, `${textSize} px scrolls sideways`).toBeLessThanOrEqual(320);
    const buttons = [
      ...(await typeButtons(page).all()),
      ...(await allergenButtons(page).all()),
      page.locator('summary'),
    ];
    expect(buttons).toHaveLength(19);
    for (const button of buttons) {
      const box = await button.boundingBox();
      const name = await button.textContent();
      if (!box) throw new Error(`${name} isn't shown`);
      expect(box.height, `${name}`).toBeGreaterThanOrEqual(44);
      expect(box.width, `${name}`).toBeGreaterThanOrEqual(44);
      expect(box.x, `${name}`).toBeGreaterThanOrEqual(0);
      expect(box.x + box.width, `${name}`).toBeLessThanOrEqual(320);
    }
    expect(await accessibilityFailures(page)).toEqual([]);
  }
});

test('a pressed button is marked by more than its colour', async ({ page }) => {
  await openMenu(page);
  const tick = (name: string) =>
    allergenButton(page, name).evaluate(
      (button) => getComputedStyle(button, '::before').visibility,
    );

  await allergenButton(page, 'Milk').click();

  expect(await tick('Milk')).toBe('visible');
  expect(await tick('Eggs')).toBe('hidden');
});

test('using the filters breaks no content policy and raises no error', async ({
  page,
}) => {
  const violations = await recordViolations(page);
  const errors: string[] = [];
  page.on('pageerror', (error) => errors.push(error.message));

  await openMenu(page);
  await typeButton(page, 'Baked buns').click();
  await allergenButton(page, 'Milk').click();
  await expect(shown(page)).toHaveCount(2);

  expect(violations).toEqual([]);
  expect(errors).toEqual([]);
});

async function expectWholeMenu(page: Page) {
  await expect(shown(page)).toHaveText(everything);
  await expect(page.getByRole('main').getByRole('button')).toHaveCount(0);
  await expect(page.getByText('Leave out allergens')).toBeHidden();
  await expect(page.getByText('Showing all')).toBeHidden();
}

test.describe('without JavaScript', () => {
  test.use({ javaScriptEnabled: false });

  test('the whole menu shows, with no filter buttons that would do nothing', async ({
    page,
  }) => {
    await page.goto('/menu/');

    await expectWholeMenu(page);
  });
});

test('the same if the script never arrives', async ({ page }) => {
  const stopped: string[] = [];
  await page.route('**/*.js', (route) => {
    stopped.push(route.request().url());
    return route.abort();
  });
  await page.goto('/menu/');

  await expectWholeMenu(page);
  expect(stopped.length).toBeGreaterThan(0);
});

test('the list does not move when the filters arrive late', async ({ page }) => {
  for (const width of [412, 1280]) {
    await page.setViewportSize({ width, height: 823 });
    let release = () => {};
    const held = new Promise<void>((done) => (release = done));
    await page.route('**/*.js', async (route) => {
      await held;
      await route.continue();
    });
    await page.goto('/menu/', { waitUntil: 'commit' });
    const list = page.locator('.board');
    await expect(list).toBeVisible();
    await page.waitForFunction(() =>
      [...document.querySelectorAll<HTMLLinkElement>('link[rel="stylesheet"]')].every(
        (link) => link.sheet,
      ),
    );
    await page.evaluate(() => document.fonts.ready);
    // Still waiting for their script
    await expect(page.getByRole('button', { name: 'Cakes' })).toBeHidden();
    const before = await list.boundingBox();

    release();
    await expect(page.getByRole('button', { name: 'Cakes' })).toBeVisible();
    expect(await list.boundingBox(), `${width} px`).toEqual(before);
    await page.unrouteAll({ behavior: 'wait' });
  }
});
