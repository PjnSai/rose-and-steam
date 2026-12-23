// The photos, as a browser fetches them
import { expect, type Page } from '@playwright/test';
import { builtPages, test } from './site';

const phone = { width: 375, height: 700 };
const copy = /^\/photos\/[a-z0-9-]+-(\d+)w-[0-9a-f]{8}\.webp$/;

// Lazy pictures load only as they come near, so go down the page a screen at a time
async function scrollToTheEnd(page: Page) {
  const height = page.viewportSize()?.height ?? 0;
  const whole = await page.evaluate(() => document.documentElement.scrollHeight);
  for (let at = 0; at <= whole; at += height) {
    await page.evaluate((top) => scrollTo(0, top), at);
    await page.evaluate(
      () => new Promise((done) => requestAnimationFrame(() => setTimeout(done, 30))),
    );
  }
  await page.waitForFunction(() => [...document.images].every((image) => image.complete));
}

// What each picture ended up with
const pictures = (page: Page) =>
  page.locator('img').evaluateAll((all) =>
    all.map((element) => {
      const image = element as HTMLImageElement;
      return {
        source: image.currentSrc ? new URL(image.currentSrc).pathname : '',
        drawn: image.naturalWidth > 0,
        shown: image.getBoundingClientRect().width,
      };
    }),
  );

test('every picture loads, as a smaller copy', async ({ page }) => {
  let seen = 0;
  for (const { path } of builtPages()) {
    await page.goto(path);
    await scrollToTheEnd(page);
    for (const picture of await pictures(page)) {
      expect(picture.drawn, `${path}: ${picture.source}`).toBe(true);
      expect(picture.source, path).toMatch(copy);
      seen++;
    }
  }
  // Nine on home, three and 35 on the menu, 27 on the whole gallery's pages, 39 on
  // its groups' (15, 7, 6, 5 and 6), and one for each of the 27 cakes
  expect(seen).toBe(9 + 38 + 27 + 39 + 27);
});

test.describe('on a phone', () => {
  // The sharpest common screens, so the largest copies a phone would ask for
  test.use({ viewport: phone, deviceScaleFactor: 3 });

  // PERF-7
  test('no page downloads more than 1 MB of pictures', async ({ page }) => {
    for (const { path } of builtPages()) {
      const sizes: number[] = [];
      const waiting: Promise<void>[] = [];
      const count = (response: import('@playwright/test').Response) => {
        if (response.request().resourceType() !== 'image') return;
        waiting.push(response.body().then((body) => void sizes.push(body.length)));
      };
      page.on('response', count);
      await page.goto(path);
      await scrollToTheEnd(page);
      await Promise.all(waiting);
      page.off('response', count);

      const total = sizes.reduce((sum, size) => sum + size, 0);
      expect(total, path).toBeLessThanOrEqual(1_000_000);
      if (path === '/menu/') expect(sizes.length).toBeGreaterThanOrEqual(35);
      if (path === '/gallery/') expect(sizes).toHaveLength(12);
    }
  });

  test('a small space gets a small copy', async ({ page }) => {
    await page.goto('/menu/');
    await scrollToTheEnd(page);

    for (const { source, shown } of await pictures(page)) {
      const width = Number(source.match(copy)?.[1]);
      // No wider than the next copy above what three dots a pixel could use
      expect(width, source).toBeLessThanOrEqual(shown <= 96 ? 288 : 720);
    }
  });
});

// Where everything sits, measured from the top of the page
const places = (page: Page) =>
  page.locator('h1, h2, li, img, footer').evaluateAll((all) =>
    all.map((element) => {
      const box = element.getBoundingClientRect();
      return [box.x, box.y + scrollY, box.width, box.height].map(Math.round).join(' ');
    }),
  );

// PERF-5, as far as pictures go. The lab test itself comes in step 12
for (const path of ['/', '/menu/', '/gallery/', '/gallery/cake-1/']) {
  test(`nothing on ${path} moves when its pictures arrive`, async ({ page }) => {
    for (const size of [phone, { width: 1280, height: 800 }]) {
      await page.setViewportSize(size);
      let release = () => {};
      const held = new Promise<void>((done) => (release = done));
      await page.route('**/photos/**', async (route) => {
        await held;
        await route.continue();
      });
      await page.goto(path, { waitUntil: 'domcontentloaded' });
      // Measured with the styles and fonts in place, so only pictures can change it
      await page.waitForFunction(() =>
        [...document.querySelectorAll<HTMLLinkElement>('link[rel="stylesheet"]')].every(
          (link) => link.sheet,
        ),
      );
      await page.evaluate(() => document.fonts.ready);
      await expect(page.locator('img').first()).toHaveJSProperty('naturalWidth', 0);
      const before = await places(page);

      release();
      await scrollToTheEnd(page);
      expect(await places(page), `${size.width} px`).toEqual(before);
      await page.unrouteAll({ behavior: 'wait' });
    }
  });
}

// PERF-5 on the lab test's phone and a smaller one, with a slow connection. The
// Lighthouse run itself comes in step 12
for (const size of [
  { width: 412, height: 823 },
  { width: 375, height: 700 },
]) {
  test(`no page jumps as it loads on a slow ${size.width} px phone`, async ({ page }) => {
    await page.setViewportSize(size);
    const browser = await page.context().newCDPSession(page);
    await browser.send('Network.enable');
    await browser.send('Network.setCacheDisabled', { cacheDisabled: true });
    // Slow 4G: 150 ms each way, about 1.6 Mbit/s down
    await browser.send('Network.emulateNetworkConditions', {
      offline: false,
      latency: 150,
      downloadThroughput: 200_000,
      uploadThroughput: 90_000,
    });
    await browser.send('Emulation.setCPUThrottlingRate', { rate: 4 });
    await page.addInitScript(() => {
      (window as unknown as { shift: number }).shift = 0;
      new PerformanceObserver((list) => {
        for (const entry of list.getEntries()) {
          (window as unknown as { shift: number }).shift += (
            entry as unknown as { value: number }
          ).value;
        }
      }).observe({ type: 'layout-shift', buffered: true });
    });

    for (const { path } of builtPages()) {
      await page.goto(path, { waitUntil: 'networkidle' });
      await page.evaluate(() => document.fonts.ready);
      const shift = await page.evaluate(
        () => (window as unknown as { shift: number }).shift,
      );
      expect(shift, path).toBeLessThanOrEqual(0.1);
    }
  });
}
