// MENU-4 and PAGE-3: the PDF holds what the built pages show. Its text is read back
// from the finished file.
import { spawnSync } from 'node:child_process';
import {
  existsSync,
  mkdirSync,
  mkdtempSync,
  readdirSync,
  readFileSync,
  rmSync,
  writeFileSync,
} from 'node:fs';
import { tmpdir } from 'node:os';
import { join, resolve } from 'node:path';
import { beforeAll, describe, expect, test } from 'vitest';
import type { Site } from '../src/data/site.ts';
import { makeMenuPdf } from '../src/print/menu-pdf.ts';
import { readPdf, type Pdf, type PdfPage } from './read-pdf.ts';

const web = resolve(import.meta.dirname, '..');
const name = 'rose-and-steam-menu.pdf';

const sample = (): Site =>
  JSON.parse(readFileSync(resolve(web, '../shared/sample-site.json'), 'utf8'));

// Builds faster, and the PDF has no photos
function withoutPhotos(data: Site): Site {
  data.home.photo = null;
  data.home.popularItems = [];
  data.gallery = [];
  for (const item of data.menu) item.photo = null;
  return data;
}

const itemOf = (data: Site, number: string) => {
  const found = data.menu.find((item) => item.number === number);
  if (!found) throw new Error(`there is no item ${number}`);
  return found;
};

function changedData(): Site {
  const data = withoutPhotos(sample());
  // Already 1 July in the UK
  data.publishedAt = '2026-06-30T23:30:00Z';
  data.contact.phone = '01632 960999';
  data.contact.mobile = '07700 900999';
  data.contact.address = {
    lines: ['Unit 2', '3 Paper Street'],
    town: 'Sampleford',
    postcode: 'ZZ2 2ZZ',
  };
  data.hours.monday = { opens: '09:30', closes: '16:45' };
  data.hours.tuesday = null;
  data.hours.wednesday = { opens: '12:00', closes: '18:00' };

  // One fewer, one more, and the other way round
  data.menu = data.menu.filter((item) => item.number !== '10').reverse();
  data.menu.push({
    ...itemOf(data, '38'),
    number: '50',
    nameEn: 'Moon Cake',
    nameZh: '月餅',
    pricePence: 100_000,
    allergens: ['tree-nuts', 'celery'],
  });
  itemOf(data, '1').pricePence = 1234;
  itemOf(data, '1').stock = { state: 'out', updatedAt: '2026-06-30T23:30:00Z' };
  itemOf(data, '2').allergens = null;
  // Text that would break the layout if it were read as HTML
  itemOf(data, '5').nameEn = 'Salt & "Lime" <b>Bun</b>';
  itemOf(data, '5').nameZh = '龍鳳包';
  itemOf(data, '8').allergens = [];
  itemOf(data, '44').variants = [
    { nameEn: 'Vanilla', nameZh: '原味', pricePence: 750 },
    { nameEn: 'Lychee', nameZh: '荔枝味', pricePence: 905 },
  ];
  return data;
}

type Run = { status: number | null; output: string; dist: string };

// "use" sees the build before it is deleted. An old PDF is always there beforehand
function build<T>(data: unknown, use: (run: Run) => T, extra: NodeJS.ProcessEnv = {}): T {
  const folder = mkdtempSync(join(tmpdir(), 'menu-pdf-'));
  try {
    const dist = join(folder, 'dist');
    mkdirSync(dist);
    writeFileSync(join(dist, name), 'an old menu');
    const env: NodeJS.ProcessEnv = { ...process.env, ...extra };
    delete env.NODE_ENV;
    delete env.VITEST;
    // With no data of its own, a build uses the sample
    delete env.SITE_JSON;
    if (data) {
      env.SITE_JSON = join(folder, 'site.json');
      writeFileSync(env.SITE_JSON, JSON.stringify(data));
    }
    const run = spawnSync(
      process.execPath,
      ['node_modules/astro/bin/astro.mjs', 'build', '--outDir', dist],
      { cwd: web, env, encoding: 'utf8' },
    );
    return use({ status: run.status, output: run.stdout + run.stderr, dist });
  } finally {
    rmSync(folder, { recursive: true, force: true });
  }
}

type Built = { menu: string; contact: string; files: string[]; bytes: Buffer };

function builtSite({ status, output, dist }: Run): Built {
  if (status !== 0) throw new Error(output);
  return {
    menu: readFileSync(join(dist, 'menu/index.html'), 'utf8'),
    contact: readFileSync(join(dist, 'contact/index.html'), 'utf8'),
    files: readdirSync(dist, { recursive: true, withFileTypes: true })
      .filter((entry) => entry.isFile())
      .map((entry) =>
        join(entry.parentPath, entry.name).slice(dist.length).replaceAll('\\', '/'),
      ),
    bytes: existsSync(join(dist, name))
      ? readFileSync(join(dist, name))
      : Buffer.alloc(0),
  };
}

const visibleText = (html: string) =>
  html
    .replace(/<[^>]*>/g, ' ')
    .replaceAll('&lt;', '<')
    .replaceAll('&gt;', '>')
    .replaceAll('&quot;', '"')
    .replaceAll('&#34;', '"')
    .replaceAll('&#39;', "'")
    .replaceAll('&amp;', '&')
    .replace(/\s+/g, ' ')
    .trim();

// The menu as the built page has it: each heading and row in order, without stock
function menuOnPage(html: string): { heading: string; rows: string[] }[] {
  const board = html.slice(html.indexOf('<div class="board">'), html.indexOf('</main>'));
  const parts = board.replace(/<p class="stock">[\s\S]*?<\/p>/g, '').split('<section');
  return parts.slice(1).map((part) => {
    const [heading = '', ...rows] = `<section${part}`
      .split(/(?=<span class="number">)/)
      .map(visibleText);
    return { heading, rows };
  });
}

const visitOnPage = (html: string) =>
  visibleText(html.slice(html.indexOf('<h2 id="visit"'), html.indexOf('</main>')));

const textOf = (pdf: Pdf) => pdf.pages.map((page) => page.text).join(' ');

const notices =
  'Portfolio demo. This bakery is made up. Nothing can be ordered. ' +
  'If you have an allergy, ask us before you order. ' +
  'Allergens shown here are examples made up for the demo.';

// Typed out by hand from the sample data and from the changes above
const top =
  `Rose & Steam menu Published 22 December 2026 ${notices} ` +
  'Visit us 12 Lantern Row Exampleton ZZ1 1ZZ ' +
  'Telephone 01632 960123 Mobile 07700 900123 ' +
  'Opening hours Monday 11am to 7pm Tuesday 11am to 6pm Wednesday Closed ' +
  'Thursday 11am to 7pm Friday 11am to 7pm Saturday 11am to 7pm Sunday 11am to 7pm';
const changedTop =
  `Rose & Steam menu Published 1 July 2026 ${notices} ` +
  'Visit us Unit 2 3 Paper Street Sampleford ZZ2 2ZZ ' +
  'Telephone 01632 960999 Mobile 07700 900999 ' +
  'Opening hours Monday 9:30am to 4:45pm Tuesday Closed Wednesday 12pm to 6pm ' +
  'Thursday 11am to 7pm Friday 11am to 7pm Saturday 11am to 7pm Sunday 11am to 7pm';

let original: Built;
let changed: Built;
let originalPdf: Pdf;
let changedPdf: Pdf;

beforeAll(async () => {
  original = build(undefined, builtSite);
  changed = build(changedData(), builtSite);
  originalPdf = await readPdf(original.bytes);
  changedPdf = await readPdf(changed.bytes);
}, 120_000);

const both = () =>
  [
    ['sample', original, originalPdf, top],
    ['changed', changed, changedPdf, changedTop],
  ] as const;

describe('the PDF and the built pages say the same', () => {
  // The whole text is compared, so nothing can be missing, extra or out of order
  test('every heading, item, price, variant and allergen, in the same order', () => {
    for (const [which, built, pdf, start] of both()) {
      const parts = menuOnPage(built.menu);
      expect(
        parts.map((part) => [part.heading, part.rows.length]),
        which,
      ).toEqual([
        ['Baked buns 餐包類', which === 'sample' ? 19 : 18],
        ['Steamed buns 蒸包類', 13],
        ['Cakes', which === 'sample' ? 3 : 4],
      ]);
      const menu = parts.flatMap((part) => [part.heading, ...part.rows]).join(' ');

      expect(textOf(pdf), which).toBe(`${start} ${menu}`);
    }
  });

  test('the address, phone numbers and opening hours', () => {
    for (const [which, built, pdf] of both()) {
      const visit = visitOnPage(built.contact);
      expect(visit, which).toMatch(/^Visit us .* Telephone .* Sunday 11am to 7pm$/);
      expect(textOf(pdf), which).toContain(visit);
    }
  });

  test('the demo notice and both lines about allergens', () => {
    for (const [which, built, pdf] of both()) {
      const page = visibleText(built.menu);
      for (const sentence of notices.match(/[^.]+\./g) ?? []) {
        expect(page.replaceAll(' .', '.'), which).toContain(sentence.trim());
        expect(textOf(pdf), which).toContain(sentence.trim());
      }
    }
  });
});

describe('what the PDF says', () => {
  test('changed data, worked out by hand', () => {
    const text = textOf(changedPdf);
    for (const row of [
      '1 Sausage Cheese Bun 芝士腸餐包 Pack of 2 £12.34 Allergens: gluten, eggs, milk, soya',
      '5 Salt & "Lime" <b>Bun</b> 龍鳳包 Pack of 2 £3.60 Allergens: gluten, eggs, milk',
      '8 Crispy Top Bun 菠蘿包 Pack of 2 £3.50 Allergens: none of the 14',
      '41 Cup Cake 奶油紙杯蛋糕 Box of 6 £2.30 each, £13.80 a box Allergens: gluten, eggs, milk',
      '44 Swiss Roll 瑞士卷 Each From £7.50 Vanilla 原味 £7.50 Lychee 荔枝味 £9.05 ' +
        'Allergens: gluten, eggs, milk',
      '50 Moon Cake 月餅 Pack of 2 £1000.00 Allergens: tree nuts, celery',
    ]) {
      expect(text).toContain(row);
    }
    expect(text).not.toContain('Egg Tart');
  });

  // R14: a gap here could be read as safe
  test('allergens that were not entered are "not known"', () => {
    expect(textOf(changedPdf)).toContain(
      '2 Roast Pork Bun 叉燒餐包 Pack of 2 £4.00 Allergens: not known',
    );
    // 17, 27 and 32 in the sample
    expect(textOf(originalPdf).match(/Allergens: not known/g)).toHaveLength(3);
    // Every item says something, whatever was entered
    expect(textOf(originalPdf).match(/Allergens: (not known|[a-z]+)/g)).toHaveLength(35);
  });

  test('it leaves out stock, which would soon be wrong', () => {
    for (const [which, , pdf] of both()) {
      expect(pdf.pages.length, which).toBeGreaterThan(0);
      expect(textOf(pdf), which).not.toMatch(/stock|sold out|\bleft\b|back on|updated/i);
    }
  });
});

describe('how the PDF is made', () => {
  test('A4, with a title, a language and headings a screen reader can use', () => {
    for (const [which, , pdf] of both()) {
      expect(pdf.pages.length, which).toBeGreaterThan(1);
      for (const { width, height } of pdf.pages) {
        // 210 x 297 mm, in points
        expect(Math.abs(width - 595.3), which).toBeLessThan(1);
        expect(Math.abs(height - 841.9), which).toBeLessThan(1);
      }
      expect(pdf, which).toMatchObject({
        title: 'Rose & Steam menu',
        language: 'en-GB',
        tagged: true,
      });
    }
  });

  test("Chinese is in the site's Chinese font, and the rest in Poppins", () => {
    for (const [which, , pdf] of both()) {
      const pieces = pdf.pages.flatMap((page) => page.pieces);
      const isChinese = (text: string) => /\p{Script=Han}/u.test(text);
      expect(pieces.filter(({ text }) => isChinese(text)).length, which).toBeGreaterThan(
        35,
      );
      for (const { text, font } of pieces) {
        expect(font, text).toMatch(
          isChinese(text) ? /\+LXGWWenKaiTC-Regular$/ : /\+Poppins-(Regular|Medium)$/,
        );
      }
    }
  });

  test('black text and no pictures', () => {
    for (const [which, , pdf] of both()) {
      expect(pdf.pages.length, which).toBeGreaterThan(0);
      for (const { operations, textColours } of pdf.pages) {
        expect(textColours, which).toEqual(['#000000']);
        expect(operations.filter((each) => /image/i.test(each))).toEqual([]);
      }
    }
  });
});

const headings = ['Baked buns', 'Steamed buns', 'Cakes'];

// A page may only start with a heading or a whole row, and only end with a whole row
function expectWholeRows(pages: PdfPage[], data: Site, which: string) {
  const starts = [
    ...headings,
    ...data.menu.map((item) => `${item.number} ${item.nameEn} `),
  ];
  expect(pages.length, which).toBeGreaterThan(1);
  pages.forEach(({ text }, i) => {
    if (i) {
      const starting = starts.some((start) => text.startsWith(start));
      expect(starting, `${which}, page ${i + 1} starts "${text.slice(0, 40)}"`).toBe(
        true,
      );
    }
    expect(text, `${which}, end of page ${i + 1}`).toMatch(/Allergens: [a-z0-9, ]+$/);
  });
}

describe('where the pages break', () => {
  test('no row is split in the built files', () => {
    expectWholeRows(originalPdf.pages, sample(), 'sample');
    expectWholeRows(changedPdf.pages, changedData(), 'changed');
  });

  // One item fewer each time, so that breaks fall in many places
  test('no row, or heading and its first row, is split wherever a break falls', async () => {
    const movedOver = new Set<string>();
    const tryWith = async (fewer: number) => {
      const data = sample();
      data.menu = data.menu.slice(fewer);
      const { pages } = await readPdf(await makeMenuPdf(data));

      expectWholeRows(pages, data, `${fewer} fewer`);
      for (const { text } of pages.slice(1)) {
        const heading = headings.find((each) => text.startsWith(each));
        if (heading) movedOver.add(heading);
      }
    };
    // Four at a time, each in a browser of its own
    for (let from = 0; from < 12; from += 4) {
      await Promise.all([0, 1, 2, 3].map((more) => tryWith(from + more)));
    }
    // Shows that a heading did meet the end of a page
    expect(movedOver.size).toBeGreaterThan(0);
  }, 60_000);

  test('the longest text the data allows stays on the paper, whole', async () => {
    const data = sample();
    const word = 'W'.repeat(100);
    const chinese = '餐'.repeat(100);
    data.contact.address = {
      lines: Array(4).fill(word),
      town: word,
      postcode: 'ZZ1 1ZZ',
    };
    const item = itemOf(data, '44');
    data.menu = [1, 2, 3].map((number) => ({
      ...item,
      number: `${number}00A`,
      nameEn: word,
      nameZh: chinese,
      pack: 'M'.repeat(40),
      variants: Array.from({ length: 20 }, () => ({
        nameEn: word,
        nameZh: chinese,
        pricePence: 100_000,
      })),
    }));
    const { pages } = await readPdf(await makeMenuPdf(data));

    const text = pages.map((page) => page.text).join('');
    // Five address lines and "Wednesday", then three items and their variants
    expect(text.match(/W/g)).toHaveLength(100 * (5 + 3 * 21) + 1);
    expect(text.match(/餐/g)).toHaveLength(100 * 3 * 21);
    for (const { pieces, width } of pages) {
      for (const { text: piece, left, right } of pieces) {
        expect(left, piece).toBeGreaterThan(20);
        expect(right, piece).toBeLessThan(width - 20);
      }
    }
  }, 30_000);
});

const linkIn = (html: string) =>
  html.match(/<a [^>]*href="([^"]*\.pdf)"[^>]*>([\s\S]*?)<\/a>/);

describe('the link and the file', () => {
  test('the menu page links to the PDF and says its real size', () => {
    for (const [which, built] of both()) {
      const [tag = '', address, words = ''] = linkIn(built.menu) ?? [];
      expect(address, which).toBe(`/${name}`);
      expect(tag, which).toMatch(/^<a [^>]*\sdownload[\s>=]/);
      expect(built.bytes.length, which).toBeGreaterThan(10_000);
      expect(visibleText(words), which).toBe(
        `Download menu (PDF), ${Math.ceil(built.bytes.length / 1000)} KB`,
      );
    }
  });

  test('visitors can reach the PDF but not the layout it was printed from', () => {
    expect(original.files.filter((file) => file.endsWith('.pdf'))).toEqual([`/${name}`]);
    expect(
      original.files
        .filter((file) => file.endsWith('.html') && !file.startsWith('/gallery/'))
        .sort(),
    ).toEqual([
      '/404.html',
      '/accessibility/index.html',
      '/allergens/index.html',
      '/contact/index.html',
      '/index.html',
      '/menu/index.html',
      '/privacy/index.html',
      '/something-went-wrong/index.html',
    ]);
    expect(original.files.filter((file) => /print/i.test(file))).toEqual([]);
  });

  test('with an empty menu there is no link and no PDF, not even an old one', () => {
    const data = withoutPhotos(sample());
    data.menu = [];
    const empty = build(data, builtSite);

    expect(visibleText(empty.menu)).toContain('The menu is being updated.');
    expect(linkIn(empty.menu)).toBeNull();
    expect(visibleText(empty.menu)).not.toMatch(/download|pdf/i);
    expect(empty.files.filter((file) => file.endsWith('.pdf'))).toEqual([]);
  }, 60_000);
});

describe('a build that fails leaves no old PDF', () => {
  const pdfIsThere = ({ status, output, dist }: Run) => ({
    status,
    output,
    pdf: existsSync(join(dist, name)),
  });

  test('when the PDF cannot be made', () => {
    const nowhere = mkdtempSync(join(tmpdir(), 'no-browser-'));
    try {
      const run = build(withoutPhotos(sample()), pdfIsThere, {
        PLAYWRIGHT_BROWSERS_PATH: nowhere,
      });

      expect(run.status).not.toBe(0);
      expect(run.output).toMatch(/menu PDF could not be made/i);
      expect(run.pdf).toBe(false);
    } finally {
      rmSync(nowhere, { recursive: true, force: true });
    }
  }, 60_000);

  test('when the data is wrong', () => {
    const data = withoutPhotos(sample());
    data.contact.phone = '01632 961000';
    const run = build(data, pdfIsThere);

    expect(run.status).not.toBe(0);
    expect(run.output).toMatch(/Ofcom/);
    expect(run.pdf).toBe(false);
  }, 60_000);
});
