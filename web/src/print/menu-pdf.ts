// The menu as a PDF, printed at build by the Chromium that Playwright installs. The
// layout it prints is made here and never written to the site.
import medium from '@fontsource/poppins/files/poppins-latin-500-normal.woff2?inline';
import mediumMore from '@fontsource/poppins/files/poppins-latin-ext-500-normal.woff2?inline';
import regular from '@fontsource/poppins/files/poppins-latin-400-normal.woff2?inline';
import regularMore from '@fontsource/poppins/files/poppins-latin-ext-400-normal.woff2?inline';
import { chromium } from '@playwright/test';
import { experimental_AstroContainer as AstroContainer } from 'astro/container';
import { chineseFont } from '../data/chinese-font.ts';
import { site } from '../data/load.ts';
import type { Site } from '../data/site.ts';
import MenuSheet from './MenuSheet.astro';
import styles from './menu-sheet.css?raw';

// Inside the styles, as the browser that prints is kept offline
async function fontFaces(menu: Site['menu']): Promise<string> {
  const chinese = `data:font/woff2;base64,${(await chineseFont(menu)).toString('base64')}`;
  return [
    ['Poppins', 400, regular],
    ['Poppins', 500, medium],
    // Letters such as ō, used only where the first has none
    ['Poppins more', 400, regularMore],
    ['Poppins more', 500, mediumMore],
    ['LXGW WenKai TC', 400, chinese],
  ]
    .map(
      ([family, weight, address]) =>
        `@font-face { font-family: '${family}'; font-weight: ${weight}; src: url(${address}); }`,
    )
    .join('\n');
}

async function print(html: string): Promise<Buffer> {
  const browser = await chromium.launch();
  try {
    const page = await browser.newPage({ javaScriptEnabled: false, offline: true });
    await page.setContent(html);
    // Without this a font that fails would quietly be swapped for another
    const failed = await page.evaluate(async () => {
      await document.fonts.ready;
      return [...document.fonts]
        .filter((font) => font.status === 'error')
        .map((font) => font.family);
    });
    if (failed.length) throw new Error(`fonts did not load: ${failed.join(', ')}`);
    // Tagged, so a screen reader finds the headings and lists
    return await page.pdf({ preferCSSPageSize: true, tagged: true });
  } finally {
    await browser.close();
  }
}

export async function makeMenuPdf(data: Site): Promise<Buffer> {
  try {
    const css = `${await fontFaces(data.menu)}\n${styles}`;
    const container = await AstroContainer.create();
    const html = await container.renderToString(MenuSheet, {
      props: { site: data, css },
      partial: false,
    });
    return await print(html);
  } catch (error) {
    throw new Error(`The menu PDF could not be made: ${(error as Error).message}`, {
      cause: error,
    });
  }
}

let made: Promise<Buffer> | undefined;

/** This build's PDF, or null if the menu is empty. The menu page needs its size and
 * the file its bytes, so it is made once and shared */
export async function menuPdf(): Promise<Buffer | null> {
  if (!site.menu.length) return null;
  made ??= makeMenuPdf(site);
  return made;
}
