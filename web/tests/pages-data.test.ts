// The pages follow the data: PAGE-3 for shop details, then the menu, its stock
// and its Chinese font. These are real builds, read as a visitor would.
import { spawnSync } from 'node:child_process';
import { existsSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join, resolve } from 'node:path';
import subsetFont from 'subset-font';
import { beforeAll, describe, expect, test } from 'vitest';

const web = resolve(import.meta.dirname, '..');
const sample = () =>
  JSON.parse(readFileSync(resolve(web, '../shared/sample-site.json'), 'utf8'));

type Built = {
  home: string;
  contact: string;
  menu: string;
  homeText: string;
  contactText: string;
  menuText: string;
  font: Buffer;
};

// What a visitor would read, with the tags taken out
const visibleText = (html: string) =>
  html
    .replace(/<head>.*<\/head>/s, '')
    .replace(/<[^>]*>/g, ' ')
    .replaceAll('&#39;', "'")
    .replaceAll('&amp;', '&')
    .replace(/\s+/g, ' ');

function build(data: unknown): Built {
  const folder = mkdtempSync(join(tmpdir(), 'site-'));
  try {
    const file = join(folder, 'site.json');
    writeFileSync(file, JSON.stringify(data));
    const env: NodeJS.ProcessEnv = { ...process.env, SITE_JSON: file };
    delete env.NODE_ENV;
    delete env.VITEST;
    const run = spawnSync(
      process.execPath,
      ['node_modules/astro/bin/astro.mjs', 'build', '--outDir', join(folder, 'dist')],
      { cwd: web, env, encoding: 'utf8' },
    );
    if (run.status !== 0) throw new Error(run.stdout + run.stderr);

    const page = (path: string) => {
      const built = join(folder, 'dist', path);
      return existsSync(built) ? readFileSync(built, 'utf8') : '';
    };
    const home = page('index.html');
    const contact = page('contact/index.html');
    const menu = page('menu/index.html');
    const font = join(folder, 'dist', 'fonts', 'chinese.woff2');
    return {
      home,
      contact,
      menu,
      homeText: visibleText(home),
      contactText: visibleText(contact),
      menuText: visibleText(menu),
      font: existsSync(font) ? readFileSync(font) : Buffer.alloc(0),
    };
  } finally {
    rmSync(folder, { recursive: true, force: true });
  }
}

// Copied by hand from the sample data
const before = [
  'Monday 11am to 7pm',
  'Tuesday 11am to 6pm',
  'Wednesday Closed',
  '01632 960123',
  '07700 900123',
  '12 Lantern Row',
  'Exampleton',
  'ZZ1 1ZZ',
];
const after = [
  'Monday 9:30am to 4:45pm',
  'Tuesday Closed',
  'Wednesday 12pm to 6pm',
  '01632 960999',
  '07700 900999',
  '3 Paper Street',
  'Sampleford',
  'ZZ2 2ZZ',
];

function changedData() {
  const data = sample();
  data.contact = {
    phone: '01632 960999',
    mobile: '07700 900999',
    address: { lines: ['3 Paper Street'], town: 'Sampleford', postcode: 'ZZ2 2ZZ' },
    deliveryMessage: 'Collection only, from the side door.',
  };
  data.hours.monday = { opens: '09:30', closes: '16:45' };
  data.hours.tuesday = null;
  data.hours.wednesday = { opens: '12:00', closes: '18:00' };
  // A file may list the days in any order
  data.hours = Object.fromEntries(Object.entries(data.hours).reverse());
  data.banner = 'Closed on 25 December.';
  data.home.message = 'Buns baked every morning.';
  data.home.popularItems = ['44', '41', '1'];
  return data;
}

// Other stock and allergens on the popular items, new Chinese names and no cakes
function restockedData() {
  const data = sample();
  data.menu = data.menu.filter((item: { type: string }) => item.type !== 'cake');
  const item = (number: string) =>
    data.menu.find((entry: { number: string }) => entry.number === number);
  const updatedAt = '2026-06-30T23:30:00Z';
  item('1').nameZh = '龍鳳包';
  item('2').stock = { state: 'out', updatedAt };
  item('2').allergens = null;
  item('8').stock = { state: 'low', count: 1, updatedAt };
  item('8').allergens = [];
  item('10').stock = { state: 'back', backOn: '2027-01-04', updatedAt };
  item('26').allergens = ['tree-nuts'];
  return data;
}

// The code points a font file can draw, read from its character map
async function charactersIn(font: Buffer): Promise<string[]> {
  if (!font.length) return [];
  const sfnt = await subsetFont(font, '', { targetFormat: 'sfnt', keepAllGlyphs: true });
  let cmap = 0;
  for (let i = 0; i < sfnt.readUInt16BE(4); i++) {
    const record = 12 + i * 16;
    if (sfnt.toString('ascii', record, record + 4) === 'cmap') {
      cmap = sfnt.readUInt32BE(record + 8);
    }
  }
  for (let i = 0; i < sfnt.readUInt16BE(cmap + 2); i++) {
    const table = cmap + sfnt.readUInt32BE(cmap + 8 + i * 8);
    // Format 4 lists ranges of characters: all the ends, then all the starts
    if (sfnt.readUInt16BE(table) !== 4) continue;
    const size = sfnt.readUInt16BE(table + 6);
    const found: string[] = [];
    for (let at = 0; at < size; at += 2) {
      const end = sfnt.readUInt16BE(table + 14 + at);
      for (let code = sfnt.readUInt16BE(table + 16 + size + at); code <= end; code++) {
        if (code !== 0xffff) found.push(String.fromCodePoint(code));
      }
    }
    return found.sort();
  }
  throw new Error('no character map of a kind this can read');
}

// Every Chinese character the menu shows, gathered straight from the data
function chineseIn(data: ReturnType<typeof sample>, headings: string): string[] {
  const names = data.menu.flatMap(
    (item: { nameZh: string; variants?: { nameZh: string }[] }) => [
      item.nameZh,
      ...(item.variants ?? []).map((variant) => variant.nameZh),
    ],
  );
  return [...new Set([...names, headings].join(''))].sort();
}

let original: Built;
let changed: Built;
let bare: Built;
let restocked: Built;
let empty: Built;

beforeAll(() => {
  original = build(sample());
  changed = build(changedData());
  const nothingPopular = sample();
  nothingPopular.home.popularItems = [];
  bare = build(nothingPopular);
  restocked = build(restockedData());
  const noMenu = sample();
  noMenu.menu = [];
  noMenu.home.popularItems = [];
  empty = build(noMenu);
}, 300_000);

describe('one source for shop details', () => {
  test('the sample hours, numbers and address are on both pages', () => {
    for (const value of before) {
      expect(original.homeText, 'home').toContain(value);
      expect(original.contactText, 'contact').toContain(value);
    }
  });

  test('changing them in the data changes both pages', () => {
    for (const value of after) {
      expect(changed.homeText, 'home').toContain(value);
      expect(changed.contactText, 'contact').toContain(value);
    }
    for (const value of before) {
      expect(changed.homeText, 'home').not.toContain(value);
      expect(changed.contactText, 'contact').not.toContain(value);
    }
  });

  test('the days run from Monday to Sunday whatever order the file has', () => {
    const week = /Monday .*Tuesday .*Wednesday .*Thursday .*Friday .*Saturday .*Sunday /;
    expect(changed.homeText).toMatch(week);
    expect(changed.contactText).toMatch(week);
  });

  test('the phone links dial the new numbers', () => {
    for (const html of [changed.home, changed.contact]) {
      expect(html).toContain('href="tel:01632960999"');
      expect(html).toContain('href="tel:07700900999"');
      expect(html).not.toContain('960123');
    }
  });
});

describe('other data on the pages', () => {
  test('the delivery message is on the contact page', () => {
    expect(original.contactText).toContain("We don't deliver. Please collect");
    expect(changed.contactText).toContain('Collection only, from the side door.');
  });

  test('the home message and notice come from the data', () => {
    expect(changed.homeText).toContain('Buns baked every morning.');
    expect(changed.homeText).toContain('Closed on 25 December.');
    expect(original.homeText).not.toContain('Closed on 25 December.');
  });

  test('popular items follow the data, with "each" and "From" prices', () => {
    // Swiss roll: the lowest of 7.00, 8.00 and 10.00. Cup cakes are priced each
    const stock = 'In stock Updated 22 Dec 2026, 9am';
    expect(changed.homeText).toContain(
      `44 Swiss Roll 瑞士卷 Each From £7.00 ${stock} ` +
        `41 Cup Cake 奶油紙杯蛋糕 Box of 6 £2.30 each ${stock} ` +
        `1 Sausage Cheese Bun 芝士腸餐包 Pack of 2 £4.00 ${stock}`,
    );
    expect(changed.homeText).not.toContain('Roast Pork Bun');
  });

  test('with no popular items there is no empty section', () => {
    expect(original.homeText).toContain('Popular items');
    expect(bare.homeText).toContain('Opening hours');
    expect(bare.homeText).not.toContain('Popular items');
  });
});

describe('stock and allergens follow the data', () => {
  const when = 'Updated 1 Jul 2026, 12:30am';

  test("a popular item that can't be had never looks available", () => {
    expect(restocked.homeText).toContain(
      `2 Roast Pork Bun 叉燒餐包 Pack of 2 £4.00 Sold out ${when} ` +
        `8 Crispy Top Bun 菠蘿包 Pack of 2 £3.50 Only 1 left ${when} ` +
        `10 Egg Tart 蛋撻 Box of 4 £5.20 Back on Monday 4 January ${when}`,
    );
  });

  test('the menu shows the same stock', () => {
    expect(restocked.menuText).toContain(`£4.00 Sold out ${when}`);
    expect(restocked.menuText).toContain(`£3.50 Only 1 left ${when}`);
    expect(restocked.menuText).toContain(`£5.20 Back on Monday 4 January ${when}`);
  });

  test('allergens not entered are "not known", and none is only what was entered', () => {
    // A row's allergens run up to the next row's number and name
    const of = (item: string) =>
      restocked.menuText.match(
        new RegExp(` ${item} .*?Allergens: (.*?) (?=\\d+A? [A-Z])`),
      )?.[1];
    expect(of('2 Roast Pork Bun')).toBe('not known');
    expect(of('8 Crispy Top Bun')).toBe('none of the 14');
    expect(restocked.menuText).toContain('Allergens: tree nuts');
  });

  // The filters read this: no attribute is "not known", an empty one is "none"
  test('each menu row tells the filters what was entered', () => {
    const rows = restocked.menu.matchAll(
      /<li([^>]*)>\s*<span class="number">(\w+)<\/span>/g,
    );
    const written = new Map(
      [...rows].map(([, attributes = '', number]) => [number, attributes.trim()]),
    );
    expect(written.get('2')).toBe('');
    expect(written.get('8')).toMatch(/^data-allergens(="")?$/);
    expect(written.get('26')).toBe('data-allergens="tree-nuts"');
  });

  test('a part of the menu with nothing in it is left out', () => {
    const heading = (name: string) => new RegExp(`<h2[^>]*>\\s*${name}`);
    expect(original.menu).toMatch(heading('Cakes'));
    expect(restocked.menu).toMatch(heading('Steamed buns'));
    expect(restocked.menu).not.toMatch(heading('Cakes'));
  });
});

describe('an empty menu', () => {
  test('still builds, and says so instead of showing empty parts', () => {
    expect(empty.menuText).toContain('The menu is being updated.');
    expect(empty.menu).not.toContain('<h2');
    expect(empty.menuText).not.toContain('Leave out allergens');
    expect(empty.homeText).not.toContain('Popular items');
  });
});

describe('the Chinese font is cut down to the characters in use', () => {
  test('it holds every Chinese character on the sample menu, and no others', async () => {
    expect(await charactersIn(original.font)).toEqual(
      chineseIn(sample(), '餐包類蒸包類'),
    );
  });

  test('new names in the data change what it holds', async () => {
    const held = await charactersIn(restocked.font);
    expect(held).toEqual(chineseIn(restockedData(), '餐包類蒸包類'));
    expect(held).toEqual(expect.arrayContaining(['龍', '鳳']));
  });

  // The font's licence asks for these to stay with any copy
  test('it keeps its copyright notice and licence address', async () => {
    const sfnt = await subsetFont(original.font, '', {
      targetFormat: 'sfnt',
      keepAllGlyphs: true,
      preserveNameIds: [13, 14],
    });
    // Names are stored two bytes a letter, high byte first
    const text = Buffer.from(sfnt.subarray(0, sfnt.length & ~1))
      .swap16()
      .toString('utf16le');
    const shifted = Buffer.from(sfnt.subarray(1, ((sfnt.length - 1) & ~1) + 1))
      .swap16()
      .toString('utf16le');
    for (const notice of [
      'Copyright 2024 The LXGW WenKai Project Authors',
      'https://openfontlicense.org',
    ]) {
      expect(text.includes(notice) || shifted.includes(notice), notice).toBe(true);
    }
  });

  // The whole Traditional Chinese file is nearly 2 MB
  test('it is small', () => {
    expect(original.font.length).toBeGreaterThan(1000);
    expect(original.font.length).toBeLessThan(60_000);
  });
});
