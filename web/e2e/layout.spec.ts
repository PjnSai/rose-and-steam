// What every page shares: the menu, footer and demo notice, and how they behave
// on a small screen, with large text and with reduced motion.
import { expect, type Locator, type Page } from '@playwright/test';
import { accessibilityFailures, builtPages, missingAddress, test } from './site';

// Written out here, not read from the pages
const notice = 'Portfolio demo. This bakery is made up. Nothing can be ordered.';
const smallPages = {
  '/allergens/': 'Allergens',
  '/privacy/': 'Privacy',
  '/accessibility/': 'Accessibility',
};
// Shown when something fails, so they are not in the menu or footer
const errorPages = ['/something-went-wrong/', missingAddress];

const allPaths = () => builtPages().map((page) => page.path);
const navLinks = (page: Page) => page.getByRole('navigation').getByRole('link');
// The gallery's other pages and its cakes are reached from the gallery itself
const inGallery = (path: string) => /^\/gallery\/./.test(path);

test('every page can be reached from the menu or footer', async ({ page, request }) => {
  const listed = allPaths().filter(
    (path) => !errorPages.includes(path) && !inGallery(path),
  );
  expect(listed).toContain('/gallery/');
  expect(listed).toEqual(expect.arrayContaining(['/', ...Object.keys(smallPages)]));
  expect(allPaths()).toContain('/something-went-wrong/');

  const targets = new Set<string>();
  for (const path of allPaths()) {
    await page.goto(path);
    // Only the two that every page has, as the gallery has more of its own
    const links = await page
      .getByRole('navigation', { name: /^(Main|Footer)$/ })
      .getByRole('link')
      .evaluateAll((all) => all.map((link) => link.getAttribute('href') ?? ''));
    expect(links, path).toEqual(expect.arrayContaining(listed));
    links.forEach((link) => targets.add(link));
  }

  for (const target of targets) {
    const response = await request.get(target, { maxRedirects: 0 });
    expect(response.status(), target).toBe(200);
  }
});

test('every page of the gallery can be reached from the gallery', async ({ page }) => {
  const reached = new Set(['/gallery/']);
  // A set also hands out what is added to it on the way
  for (const path of reached) {
    await page.goto(path);
    const links = await page
      .getByRole('main')
      .getByRole('link')
      .evaluateAll((all) => all.map((link) => link.getAttribute('href') ?? ''));
    links.filter(inGallery).forEach((link) => reached.add(link));
  }

  const built = allPaths().filter((path) => path.startsWith('/gallery/'));
  expect(built.length).toBeGreaterThan(30);
  expect([...reached].sort()).toEqual(built.sort());
});

test('the links open their pages and mark the current one', async ({ page }) => {
  const current = page.locator('[aria-current="page"]');
  await page.goto('/');

  for (const [path, name] of Object.entries(smallPages)) {
    await page
      .getByRole('navigation', { name: 'Footer' })
      .getByRole('link', { name })
      .click();

    await expect(page).toHaveURL(path);
    await expect(page).toHaveTitle(`${name} | Rose & Steam`);
    await expect(page.getByRole('heading', { level: 1, name })).toBeVisible();
    await expect(current).toHaveText(name);
    // Pink, and underlined so that colour isn't the only sign
    await expect(current).toHaveCSS('color', 'rgb(214, 0, 108)');
    await expect(current).toHaveCSS('text-decoration-line', 'underline');
  }

  await page
    .getByRole('navigation', { name: 'Main' })
    .getByRole('link', { name: 'Home' })
    .click();
  await expect(page).toHaveURL('/');
  await expect(current).toHaveText('Home');
});

test('the something went wrong page gives a way back', async ({ page }) => {
  await page.goto('/something-went-wrong/');

  await expect(page.getByRole('heading', { name: 'Something went wrong' })).toBeVisible();
  await page.getByRole('link', { name: 'Go to the home page' }).click();
  await expect(page).toHaveURL('/');
});

test('every page shows the demo notice without scrolling', async ({ page }) => {
  for (const path of allPaths()) {
    await page.goto(path);

    const shown = page.getByText(notice);
    await expect(shown, path).toBeInViewport({ ratio: 1 });
    // Being there is not enough: it must be dark text on the pale blue, not hidden
    const seen = await shown.evaluate((element) => {
      let opacity = 1;
      let background = '';
      for (let at: Element | null = element; at; at = at.parentElement) {
        const style = getComputedStyle(at);
        opacity *= Number(style.opacity);
        if (!background && style.backgroundColor !== 'rgba(0, 0, 0, 0)') {
          background = style.backgroundColor;
        }
      }
      return { text: getComputedStyle(element).color, background, opacity };
    });
    expect(seen, path).toEqual({
      text: 'rgb(17, 17, 17)',
      background: 'rgb(227, 242, 249)',
      opacity: 1,
    });
  }
});

// The most characters on any one line of any paragraph
const longestLine = (page: Page) =>
  page.locator('p').evaluateAll((paragraphs) => {
    const range = document.createRange();
    let longest = 0;
    for (const paragraph of paragraphs) {
      const lines = new Map<number, number>();
      const walker = document.createTreeWalker(paragraph, NodeFilter.SHOW_TEXT);
      for (let node = walker.nextNode(); node; node = walker.nextNode()) {
        for (let i = 0; i < (node.textContent?.length ?? 0); i++) {
          range.setStart(node, i);
          range.setEnd(node, i + 1);
          const rect = range.getClientRects()[0];
          if (!rect?.width) continue;
          const line = Math.round(rect.top);
          lines.set(line, (lines.get(line) ?? 0) + 1);
        }
      }
      longest = Math.max(longest, ...lines.values());
    }
    return longest;
  });

test('lines hold no more than 65 characters', async ({ page }) => {
  await page.setViewportSize({ width: 1280, height: 720 });

  for (const path of allPaths()) {
    await page.goto(path);
    await page.evaluate(() => document.fonts.ready);

    expect(await longestLine(page), path).toBeLessThanOrEqual(65);
  }
});

async function expectToFit(page: Page, path: string) {
  const width = page.viewportSize()?.width ?? 0;
  const contentWidth = await page.evaluate(() => document.documentElement.scrollWidth);
  expect(contentWidth, `${path} scrolls sideways`).toBeLessThanOrEqual(width);
  await expect(page.getByText(notice), path).toBeVisible();

  // Nothing may stick out past the screen or be cut off inside its own box.
  // The skip link is left out, as it is hidden on purpose until it has focus.
  await page.evaluate(() => document.fonts.ready);
  const lost = await page.locator('body *:not([href="#main"])').evaluateAll((all) =>
    all
      .filter((element) => {
        const box = element.getBoundingClientRect();
        const cutOff =
          getComputedStyle(element).overflow !== 'visible' &&
          (element.scrollWidth > element.clientWidth ||
            element.scrollHeight > element.clientHeight);
        const offScreen =
          box.left < 0 || box.right > document.documentElement.clientWidth + 0.5;
        return cutOff || offScreen;
      })
      .map((element) => element.outerHTML.slice(0, 80)),
  );
  expect(lost, `${path} has content cut off`).toEqual([]);

  const links = await navLinks(page).all();
  expect(links.length, path).toBeGreaterThan(0);
  for (const link of links) {
    const box = await link.boundingBox();
    if (!box) throw new Error(`${path}: a menu or footer link isn't shown`);
    expect(box.x, path).toBeGreaterThanOrEqual(0);
    expect(box.x + box.width, path).toBeLessThanOrEqual(width);
    expect(box.height, path).toBeGreaterThanOrEqual(44);
  }
}

test('every page works 320 pixels wide', async ({ page }) => {
  await page.setViewportSize({ width: 320, height: 568 });

  for (const path of allPaths()) {
    await page.goto(path);

    await expectToFit(page, path);
    expect(await accessibilityFailures(page), path).toEqual([]);
  }
});

// The size of every element that holds text of its own
const textSizes = (page: Page) =>
  page
    .locator('body *')
    .evaluateAll((all) =>
      all
        .filter((element) =>
          [...element.childNodes].some(
            (node) => node.nodeType === Node.TEXT_NODE && node.textContent?.trim(),
          ),
        )
        .map((element) => parseFloat(getComputedStyle(element).fontSize)),
    );

test('every page works with text at 200%', async ({ page }) => {
  // The browser's own text size setting, which is 16 px unless the visitor changes it
  const browser = await page.context().newCDPSession(page);
  await browser.send('Page.enable');
  const setTextSize = (standard: number) =>
    browser.send('Page.setFontSizes', { fontSizes: { standard } });

  // A desktop screen, and the harder case of a small phone as well
  for (const width of [1280, 320]) {
    await page.setViewportSize({ width, height: 720 });

    for (const path of allPaths()) {
      await setTextSize(16);
      await page.goto(path);
      const normal = await textSizes(page);
      expect(normal.length, path).toBeGreaterThan(0);

      await setTextSize(32);
      await page.goto(path);

      expect(await textSizes(page), path).toEqual(normal.map((size) => size * 2));
      await expectToFit(page, path);
    }
  }
});

// Where everything but the skip link is on the page, however far it is scrolled
const places = (page: Page) =>
  page.locator('body, body *:not([href="#main"])').evaluateAll((all) =>
    all.map((element) => {
      // Such as a script tag, which would seem to move as the page scrolls
      if (!element.getClientRects().length) return 'not drawn';
      const { x, y, width, height } = element.getBoundingClientRect();
      return [x + scrollX, y + scrollY, width, height].map(Math.round).join(' ');
    }),
  );

test('the first Tab press offers a way past the menu', async ({ page }) => {
  const browser = await page.context().newCDPSession(page);
  await browser.send('Page.enable');

  for (const [width, textSize] of [
    [1280, 16],
    [1280, 32],
    [320, 16],
    [320, 32],
  ] as const) {
    const label = `${width} px, ${textSize} px text`;
    await page.setViewportSize({ width, height: 568 });
    await browser.send('Page.setFontSizes', { fontSizes: { standard: textSize } });
    await page.goto('/allergens/');
    await page.evaluate(() => document.fonts.ready);
    const before = await places(page);
    await page.keyboard.press('Tab');

    const skip = page.getByRole('link', { name: 'Skip to content' });
    await expect(skip, label).toBeFocused();
    await expect(skip, label).toBeInViewport({ ratio: 1 });
    expect((await skip.boundingBox())?.height, label).toBeGreaterThanOrEqual(44);
    // Over the page, and moves nothing on it
    expect(await places(page), label).toEqual(before);
    await expect(skip, label).toHaveCSS('color', 'rgb(17, 17, 17)');
    await expect(skip, label).toHaveCSS('background-color', 'rgb(255, 255, 255)');
    const seen = await skip.evaluate((element) => {
      const { left, top, right, bottom } = element.getBoundingClientRect();
      const { outlineOffset, outlineWidth } = getComputedStyle(element);
      const outside = Math.max(0, parseFloat(outlineOffset) + parseFloat(outlineWidth));
      const across = [left + 1, (left + right) / 2, right - 1];
      const down = [top + 1, (top + bottom) / 2, bottom - 1];
      return {
        nothingOnTop: across.every((x) =>
          down.every((y) => document.elementFromPoint(x, y) === element),
        ),
        outlineOnScreen:
          left >= outside && top >= outside && right + outside <= innerWidth,
        textFits: element.scrollWidth <= element.clientWidth,
      };
    });
    expect(seen, label).toEqual({
      nothingOnTop: true,
      outlineOnScreen: true,
      textFits: true,
    });
    await page.keyboard.press('Enter');
    await expect(page.getByRole('main'), label).toBeFocused();
  }
});

const look = (control: Locator) =>
  control.evaluate((element) => {
    const style = getComputedStyle(element);
    return {
      hovered: element.matches(':hover'),
      color: style.color,
      background: style.backgroundColor,
      line: style.textDecorationLine,
      thickness: style.textDecorationThickness,
      shadow: style.boxShadow,
      outline: `${style.outlineStyle} ${style.outlineWidth}`,
    };
  });

async function mouseTargets(page: Page, path: string, which: string) {
  await page.goto(path);
  await page
    .locator('details')
    .evaluateAll((all) => all.forEach((section) => section.setAttribute('open', '')));
  await page.evaluate(() => document.fonts.ready);
  const targets = await page.locator(which).all();
  expect(targets.length, path).toBeGreaterThan(0);
  return targets;
}

test('a mouse over any link or button shows it, and nothing moves', async ({ page }) => {
  // Between them these have every kind of link and button. The menu and footer are
  // the same on each, so they are tried once
  const inMain = 'main :is(a, button, summary)';
  for (const [path, which] of [
    ['/', `header a, footer a, ${inMain}`],
    ['/menu/', inMain],
    ['/gallery/2/', inMain],
    ['/gallery/cake-5/', inMain],
    ['/contact/', inMain],
  ] as const) {
    const targets = await mouseTargets(page, path, which);
    const still = await places(page);

    for (const target of targets) {
      const { what, kind } = await target.evaluate((element) => ({
        what: element.outerHTML.slice(0, 80),
        kind: element.querySelector('img')
          ? 'photo'
          : element.matches('.button')
            ? 'main button'
            : element.tagName,
      }));
      const label = `${path}: ${what}`;
      const before = await look(target);
      expect(before.hovered, label).toBe(false);
      await target.hover();
      const after = await look(target);
      expect(after.hovered, label).toBe(true);

      if (kind === 'main button') {
        // The other way round, so the contrast is the same
        expect(before, label).toMatchObject({
          color: 'rgb(255, 255, 255)',
          background: 'rgb(0, 0, 0)',
        });
        expect(after, label).toMatchObject({
          color: 'rgb(0, 0, 0)',
          background: 'rgb(255, 255, 255)',
        });
        expect(after.shadow, label).toContain('inset');
      } else {
        expect([after.color, after.background], label).toEqual([
          before.color,
          before.background,
        ]);
      }
      if (kind === 'photo') {
        expect(before.outline, label).toMatch(/^none/);
        expect(after.outline, label).toMatch(/^solid [23]px$/);
      }
      if (kind === 'A' || kind === 'SUMMARY') {
        expect(after.line, label).toBe('underline');
        // "auto" is about 1 px at this size
        if (before.line === 'underline') expect(before.thickness, label).toBe('auto');
        expect(parseFloat(after.thickness), label).toBeGreaterThanOrEqual(2);
      }
      if (kind === 'BUTTON') {
        expect(before.shadow, label).toBe('none');
        expect(after.shadow, label).toContain('inset');
      }
      expect(await places(page), label).toEqual(still);
      // Back to the notice, which is not a link
      await page.evaluate(() => scrollTo(0, 0));
      await page.mouse.move(0, 0);
    }
  }
});

test.describe('on a touch screen', () => {
  test.use({ hasTouch: true, isMobile: true, viewport: { width: 390, height: 800 } });

  test('nothing looks as if a mouse were over it', async ({ page }) => {
    // One of each kind
    for (const [path, which] of [
      ['/', '.name, [aria-current], .button, .next li:first-child a'],
      ['/menu/', 'summary, [data-type=""], [data-type="cake"].option'],
      ['/gallery/2/', '.wall li:first-child a, a[rel="next"]'],
    ] as const) {
      const targets = await mouseTargets(page, path, which);
      expect(await page.evaluate(() => matchMedia('(hover: none)').matches)).toBe(true);
      for (const target of targets) {
        const before = await look(target);
        await target.hover();
        expect(await look(target), path).toEqual({ ...before, hovered: true });
        await page.evaluate(() => scrollTo(0, 0));
        await page.mouse.move(0, 0);
      }
    }
  });
});

// The menu's filters in page order, typed out so that a missing one is noticed
const filterControls = [
  'All',
  'Baked buns',
  'Steamed buns',
  'Cakes',
  'Leave out allergens',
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

test('Tab reaches every link and filter control, and each shows it has focus', async ({
  page,
}) => {
  const controls = 'a[href], button, summary';

  for (const path of allPaths()) {
    await page.goto(path);
    // The allergen buttons can only be tabbed to while their section is open
    await page
      .locator('details')
      .evaluateAll((all) => all.forEach((section) => section.setAttribute('open', '')));
    const links = await page.getByRole('link').count();
    expect(links, path).toBeGreaterThan(0);

    const stops = await page.locator(controls).evaluateAll((all) =>
      all.map((element) => ({
        tag: element.tagName,
        name: element.textContent?.trim(),
      })),
    );
    expect(
      stops.filter((stop) => stop.tag === 'A'),
      path,
    ).toHaveLength(links);
    expect(
      stops.filter((stop) => stop.tag !== 'A').map((stop) => stop.name),
      path,
    ).toEqual(path === '/menu/' ? filterControls : []);

    for (const [i, stop] of stops.entries()) {
      await page.keyboard.press('Tab');
      const focused = page.locator(':focus');
      const what = `${path}: ${stop.name}`;

      // -1 is something not on the list, and any other number one out of turn
      expect(
        await focused.evaluate(
          (element, list) => [...document.querySelectorAll(list)].indexOf(element),
          controls,
        ),
        what,
      ).toBe(i);
      await expect(focused, what).not.toHaveCSS('outline-style', 'none');
      await expect(focused, what).not.toHaveCSS('outline-width', '0px');
    }

    // Nothing else after the last one
    await page.keyboard.press('Tab');
    expect(await page.evaluate(() => document.activeElement?.tagName), path).toBe('BODY');
  }
});

test('text is in Poppins, served from this site', async ({ page }) => {
  const downloaded: string[] = [];
  page.on('request', (request) => {
    if (request.resourceType() !== 'font') return;
    // "/_astro/name.hash.woff2" becomes "name"
    downloaded.push(new URL(request.url()).pathname.replace(/^.*\/|\..*$/g, ''));
  });
  await page.goto('/allergens/');

  await expect(page.locator('body')).toHaveCSS('font-family', /^"?Poppins/);
  const loaded = await page.evaluate(async () => {
    await document.fonts.ready;
    return [...document.fonts]
      .filter((font) => font.status === 'loaded')
      .map((font) => `${font.family.replaceAll('"', '')} ${font.weight}`);
  });
  expect(loaded).toEqual(expect.arrayContaining(['Poppins 400', 'Poppins 500']));
  // An English page needs the basic Latin files and no others
  expect(downloaded.sort()).toEqual([
    'poppins-latin-400-normal',
    'poppins-latin-500-normal',
  ]);
});

type Fade = { fade?: number[] };

// Follows a link and returns how long each part of the page change animated
async function animationsOnFollowingALink(page: Page) {
  await page.addInitScript(() => {
    addEventListener('pagereveal', async (event) => {
      const { viewTransition } = event as Event & {
        viewTransition: ViewTransition | null;
      };
      await viewTransition?.ready;
      (window as Fade).fade = document
        .getAnimations()
        .map((animation) => Number(animation.effect?.getTiming().duration));
    });
  });
  await page.goto('/');
  await page
    .getByRole('navigation', { name: 'Footer' })
    .getByRole('link', { name: 'Allergens' })
    .click();
  await page.waitForURL('/allergens/');
  await page.waitForFunction(() => (window as Fade).fade !== undefined);
  return page.evaluate(() => (window as Fade).fade ?? []);
}

test('pages fade softly from one to the next', async ({ page }) => {
  await page.emulateMedia({ reducedMotion: 'no-preference' });

  const durations = await animationsOnFollowingALink(page);

  expect(durations.length).toBeGreaterThan(0);
  for (const duration of durations) {
    expect(duration).toBeGreaterThanOrEqual(150);
    expect(duration).toBeLessThanOrEqual(250);
  }
});

test('with reduced motion nothing moves', async ({ page }) => {
  await page.emulateMedia({ reducedMotion: 'reduce' });

  expect(await animationsOnFollowingALink(page)).toEqual([]);
  for (const path of allPaths()) {
    await page.goto(path);

    expect(await page.evaluate(() => document.getAnimations().length), path).toBe(0);
    await expect(page.locator('html'), path).toHaveCSS('scroll-behavior', 'auto');
    // Also catches movement that would only start on hover or focus
    const canMove = await page.locator('*').evaluateAll((all) =>
      all
        .filter((element) => {
          const style = getComputedStyle(element);
          return (
            style.animationName !== 'none' ||
            style.transitionDuration.split(', ').some((time) => time !== '0s')
          );
        })
        .map((element) => element.tagName),
    );
    expect(canMove, path).toEqual([]);
  }
});
