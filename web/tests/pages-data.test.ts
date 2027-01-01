// The pages follow the data: PAGE-3 for shop details, then the menu, its stock,
// its photos and its Chinese font. These are real builds, read as a visitor would.
import { spawnSync } from 'node:child_process';
import {
  cpSync,
  existsSync,
  mkdtempSync,
  readdirSync,
  readFileSync,
  rmSync,
  statSync,
  writeFileSync,
} from 'node:fs';
import { tmpdir } from 'node:os';
import { join, resolve } from 'node:path';
import sharp from 'sharp';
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
  // The HTML at each address, such as "/gallery/2/"
  pages: Map<string, string>;
  // Every file in the build, as an address
  files: string[];
  bytes: (address: string) => number;
};

// What a visitor would read, with the tags taken out
const visibleText = (html: string) =>
  html
    .replace(/<head>.*<\/head>/s, '')
    .replace(/<[^>]*>/g, ' ')
    .replaceAll('&#39;', "'")
    .replaceAll('&amp;', '&')
    .replace(/\s+/g, ' ');

function measure(dist: string): Pick<Built, 'files' | 'bytes'> {
  const names = readdirSync(dist, { recursive: true, encoding: 'utf8' });
  const sizes = new Map(
    names.map((name) => [
      `/${name.replaceAll('\\', '/')}`,
      statSync(join(dist, name)).size,
    ]),
  );
  return { files: [...sizes.keys()], bytes: (address) => sizes.get(address) ?? NaN };
}

function readPages(dist: string): Map<string, string> {
  const names = readdirSync(dist, { recursive: true, encoding: 'utf8' });
  return new Map(
    names
      .filter((name) => name.endsWith('index.html'))
      .map((name) => [
        `/${name.replaceAll('\\', '/').replace(/index\.html$/, '')}`,
        readFileSync(join(dist, name), 'utf8'),
      ]),
  );
}

// "photos" may replace the stored photos with others of the same names
function build(data: unknown, photos?: (folder: string) => void): Built {
  const folder = mkdtempSync(join(tmpdir(), 'site-'));
  try {
    const file = join(folder, 'site.json');
    writeFileSync(file, JSON.stringify(data));
    // Photos sit beside the data file
    cpSync(resolve(web, '../shared/photos'), join(folder, 'photos'), { recursive: true });
    photos?.(join(folder, 'photos'));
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
      pages: readPages(join(folder, 'dist')),
      ...measure(join(folder, 'dist')),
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
  const another = { ...data.menu[0].photo, alt: 'Another cake' };
  data.gallery.unshift({
    designNo: 999,
    photo: another,
    description: 'A cake',
    tags: [],
  });
  return data;
}

// Other stock on the popular items, other allergens, new Chinese names and no cakes
function restockedData() {
  const data = sample();
  data.menu = data.menu.filter((item: { type: string }) => item.type !== 'cake');
  const item = (number: string) =>
    data.menu.find((entry: { number: string }) => entry.number === number);
  const updatedAt = '2026-06-30T23:30:00Z';
  item('1').nameZh = '龍鳳包';
  item('2').allergens = null;
  item('8').stock = { state: 'low', count: 1, updatedAt };
  item('8').allergens = [];
  item('10').stock = { state: 'back', backOn: '2027-01-04', updatedAt };
  item('26').allergens = ['tree-nuts'];
  item('27').stock = { state: 'out', updatedAt };
  item('27').photo = null;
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
let few: Built;
let alone: Built;

beforeAll(() => {
  original = build(sample());
  changed = build(changedData());
  const nothingPopular = sample();
  nothingPopular.home.popularItems = [];
  nothingPopular.home.photo = null;
  nothingPopular.gallery = [];
  bare = build(nothingPopular);
  restocked = build(restockedData());
  const noMenu = sample();
  noMenu.menu = [];
  noMenu.home.popularItems = [];
  empty = build(noMenu);
  few = build({ ...sample(), gallery: sample().gallery.slice(0, 3) });
  alone = build({ ...sample(), gallery: sample().gallery.slice(0, 2) });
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
    // Buns come before cakes, whatever order the list has
    expect(changed.homeText).toContain(
      `Baked buns 餐包類 1 Sausage Cheese Bun 芝士腸餐包 Pack of 2 £4.00 ${stock} ` +
        `See all baked buns Cakes ` +
        `44 Swiss Roll 瑞士卷 Each From £7.00 ${stock} ` +
        `41 Cup Cake 奶油紙杯蛋糕 Box of 6 £2.30 each, £13.80 a box ${stock} See all cakes`,
    );
    expect(changed.homeText).not.toContain('Crispy Top Bun');
    expect(changed.homeText).not.toContain('Steamed buns 蒸包類');
  });

  test('with no popular items there is no empty section', () => {
    expect(original.homeText).toContain('See all baked buns');
    expect(bare.homeText).toContain('Opening hours');
    expect(bare.homeText).not.toMatch(/See all|餐包類|蒸包類/);
  });
});

describe('stock and allergens follow the data', () => {
  const when = 'Updated 1 Jul 2026, 12:30am';

  test("a popular item that can't be had never looks available", () => {
    expect(restocked.homeText).toContain(
      `8 Crispy Top Bun 菠蘿包 Pack of 2 £3.50 Only 1 left ${when} ` +
        `10 Egg Tart 蛋撻 Box of 4 £5.20 Back on Monday 4 January ${when} ` +
        `See all baked buns Steamed buns 蒸包類 ` +
        `27 Steamed Chinese Sausage Bun 臘腸蒸包 Pack of 2 £3.60 Sold out ${when}`,
    );
  });

  test('the menu shows the same stock', () => {
    expect(restocked.menuText).toContain(`£3.60 Sold out ${when}`);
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
    expect(empty.homeText).not.toContain('See all');
    expect(empty.menu).not.toContain('<img');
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

// The pictures in one part of a page, found by the part's class
const picturesIn = (html: string, part: string) =>
  html.match(new RegExp(`<(section|div) class="${part}[ "][\\s\\S]*?</\\1>`))?.[0] ?? '';
const tags = (html: string) => html.match(/<img[^>]*>/g) ?? [];
const attribute = (tag: string, name: string) =>
  tag.match(new RegExp(` ${name}="([^"]*)"`))?.[1];
// "/photos/item-2-360w-0a1b2c3d.webp" is a copy of "item-2"
const stored = (tag: string) =>
  attribute(tag, 'src')?.match(/^\/photos\/(.+)-\d+w-[0-9a-f]{8}\.webp$/)?.[1];

describe('photos follow the data', () => {
  test('the custom cakes band shows the first gallery cake, then the next three', () => {
    const alt = (built: Built) =>
      tags(picturesIn(built.home, 'band')).map((tag) => attribute(tag, 'alt'));
    const cakes = sample().gallery.map((cake: Cake) => cake.photo.alt);

    expect(alt(original)).toEqual(cakes.slice(0, 4));
    expect(alt(changed)).toEqual(['Another cake', ...cakes.slice(0, 3)]);
    expect(alt(few)).toEqual(cakes.slice(0, 3));
    expect(alt(alone)).toEqual(cakes.slice(0, 2));
  });

  test('with no gallery cakes the band has no picture', () => {
    expect(picturesIn(bare.home, 'band')).toContain('Custom cakes');
    expect(picturesIn(bare.home, 'band')).not.toContain('<img');
  });

  test('with no home photo the message is still there, with no picture', () => {
    expect(picturesIn(original.home, 'shop')).toContain('<img');
    expect(bare.home).toContain('class="shop plain"');
    expect(bare.homeText).toContain('Baked buns, steamed buns and cakes.');
    expect(tags(bare.home)).toEqual([]);
  });

  test('the menu top follows the popular items that have a photo', () => {
    const strip = (built: Built) =>
      tags(picturesIn(built.menu, 'width strip')).map(stored);

    expect(strip(original)).toEqual(['item-8', 'item-10', 'item-27']);
    // Item 27 has none here, so the fourth popular item moves up
    expect(strip(restocked)).toEqual(['item-8', 'item-10', 'item-32']);
    expect(strip(changed)).toEqual(['item-44', 'item-41', 'item-1']);
    expect(bare.menu).not.toContain('class="width strip"');
  });

  test('an item with no photo gets no picture on either page', () => {
    for (const html of [restocked.home, restocked.menu]) {
      expect(tags(html).map(stored)).not.toContain('item-27');
      expect(tags(html).map(stored)).toContain('item-8');
    }
  });

  test('every picture asked for is in the build, and no stored file is', () => {
    const asked = [...original.pages.values()]
      .flatMap(tags)
      .flatMap((tag) => [
        attribute(tag, 'src') ?? '',
        ...(attribute(tag, 'srcset') ?? '').split(', ').map((each) => each.split(' ')[0]),
      ]);
    expect(asked.length).toBeGreaterThan(40);
    for (const address of asked) expect(original.files).toContain(address);

    const pictures = original.files.filter((name) => /\.(jpe?g|png|webp)$/.test(name));
    for (const name of pictures) {
      expect(name).toMatch(/^\/photos\/[a-z0-9-]+-\d+w-[0-9a-f]{8}\.webp$/);
    }
  });

  test('each picture says its size and what it shows', () => {
    for (const tag of [...original.pages.values()].flatMap(tags)) {
      for (const name of ['width', 'height', 'alt', 'sizes', 'srcset']) {
        expect(attribute(tag, name), `${name} on ${tag}`).toBeTruthy();
      }
    }
  });

  test('only pictures on the first screen load at once', () => {
    const [hero, ...rest] = tags(original.home);
    expect(attribute(hero ?? '', 'fetchpriority')).toBe('high');
    expect(attribute(hero ?? '', 'loading')).toBeUndefined();
    // Four popular items, the cake and the next three
    expect(rest).toHaveLength(8);
    for (const tag of rest) expect(attribute(tag, 'loading')).toBe('lazy');

    const menu = tags(original.menu);
    expect(menu).toHaveLength(3 + 35);
    expect(menu.map((tag) => attribute(tag, 'loading'))).toEqual([
      ...Array(3).fill(undefined),
      ...Array(35).fill('lazy'),
    ]);

    // One row of the wall on a wide screen, and a cake's own photo
    const loading = (path: string) =>
      tags(page(original, path)).map((tag) => attribute(tag, 'loading') ?? 'at once');
    expect(loading('/gallery/')).toEqual([
      ...Array(3).fill('at once'),
      ...Array(9).fill('lazy'),
    ]);
    expect(loading('/gallery/cake-2/')).toEqual(['at once']);
  });
});

type Cake = { designNo: number; photo: { alt: string }; description: string };

const page = (built: Built, path: string) => {
  const html = built.pages.get(path);
  if (html === undefined) throw new Error(`${path} is not built`);
  return html;
};
const inside = (html: string, tag: string) =>
  html.match(new RegExp(`<${tag}[ >][\\s\\S]*</${tag}>`))?.[0] ?? '';
const links = (html: string) =>
  [...html.matchAll(/<a [^>]*href="([^"]*)"/g)].map((match) => match[1]);
const cakeLinks = (html: string) =>
  links(inside(html, 'main')).filter((link) => link?.startsWith('/gallery/cake-'));

describe('the gallery follows the data', () => {
  test('it has a page for each 12 cakes, each group and each cake, and no others', () => {
    const built = [...original.pages.keys()].filter((path) =>
      path.startsWith('/gallery/'),
    );

    expect(built.sort()).toEqual(
      [
        '/gallery/',
        '/gallery/2/',
        '/gallery/3/',
        '/gallery/fruit/',
        '/gallery/fruit/2/',
        '/gallery/flowers/',
        '/gallery/chocolate/',
        '/gallery/childrens/',
        '/gallery/tiered/',
        ...Array.from({ length: 27 }, (_, i) => `/gallery/cake-${i + 1}/`),
      ].sort(),
    );
  });

  test('its pages have the cakes in the order of the data', () => {
    const cakes = (from: number, to: number) =>
      Array.from({ length: to - from + 1 }, (_, i) => `/gallery/cake-${from + i}/`);

    expect(cakeLinks(page(original, '/gallery/'))).toEqual(cakes(1, 12));
    expect(cakeLinks(page(original, '/gallery/2/'))).toEqual(cakes(13, 24));
    expect(cakeLinks(page(original, '/gallery/3/'))).toEqual(cakes(25, 27));
    // Number 999 is first in this one's data
    expect(cakeLinks(page(changed, '/gallery/'))).toEqual([
      '/gallery/cake-999/',
      ...cakes(1, 11),
    ]);
  });

  test('previous and next follow the data, not the design numbers', () => {
    expect(cakeLinks(page(changed, '/gallery/cake-999/'))).toEqual(['/gallery/cake-1/']);
    expect(cakeLinks(page(changed, '/gallery/cake-1/'))).toEqual([
      '/gallery/cake-999/',
      '/gallery/cake-2/',
    ]);
    expect(cakeLinks(page(changed, '/gallery/cake-27/'))).toEqual(['/gallery/cake-26/']);
  });

  test('a cake with no groups offers none', () => {
    expect(visibleText(page(original, '/gallery/cake-1/'))).toContain('More cakes in');
    expect(visibleText(page(changed, '/gallery/cake-999/'))).not.toContain(
      'More cakes in',
    );
  });

  test('a cake page describes the cake, without its number or a price', () => {
    for (const { designNo, description, photo } of sample().gallery as Cake[]) {
      const html = page(original, `/gallery/cake-${designNo}/`);
      const text = visibleText(inside(html, 'main'));

      expect(text).toContain(description);
      expect(tags(html).map((tag) => attribute(tag, 'alt'))).toEqual([photo.alt]);
      expect(text).not.toMatch(/\d|£/);
      expect(html.match(/<title>(.*)<\/title>/)?.[1]?.replaceAll('&#39;', "'")).toBe(
        `${description.replace(/\.$/, '')} | Rose &amp; Steam`,
      );
      // The form it needs is iteration 6
      expect(text).not.toMatch(/\bask\b/i);
    }
  });

  test('home links to the gallery only if it has a cake', () => {
    expect(links(picturesIn(original.home, 'band'))).toEqual([
      '/gallery/',
      '/gallery/cake-2/',
      '/gallery/cake-3/',
      '/gallery/cake-4/',
    ]);
    expect(links(picturesIn(few.home, 'band'))).toEqual([
      '/gallery/',
      '/gallery/cake-2/',
      '/gallery/cake-3/',
    ]);
    expect(links(bare.home).filter((link) => link?.startsWith('/gallery'))).toEqual([]);
    expect(picturesIn(bare.home, 'band')).not.toContain('<ul');
  });

  test('an empty gallery says so, and shows no groups or page links', () => {
    const main = inside(page(bare, '/gallery/'), 'main');

    expect(visibleText(main)).toContain('The gallery is being updated.');
    expect(main).not.toMatch(/<nav|<img|<ul/);
    expect([...bare.pages.keys()].filter((path) => path.startsWith('/gallery'))).toEqual([
      '/gallery/',
    ]);
  });

  test('two tags that would share an address stop the build', () => {
    const data = sample();
    data.gallery[4].tags = ['fruit'];

    expect(() => build(data)).toThrow(/\/gallery\/4\/tags\/0: "fruit".*"Fruit"/);
  });
});

// Busy pictures just under the stored photo limit, which compress badly
async function heavy(width: number, height: number): Promise<Buffer> {
  const noise = await sharp({
    create: {
      width,
      height,
      channels: 3,
      // Painted over by the noise, but the types ask for it
      background: '#888',
      noise: { type: 'gaussian', mean: 140, sigma: 60 },
    },
  })
    .blur(1.1)
    .png()
    .toBuffer();
  for (let quality = 90; ; quality -= 3) {
    const bytes = await sharp(noise).webp({ quality }).toBuffer();
    if (bytes.length <= 400_000) return bytes;
  }
}

// The copy a 375 px phone with three dots to a pixel takes, going by "sizes"
function chosen(tag: string): string {
  const slot = attribute(tag, 'sizes')?.split(', ').at(-1) ?? '';
  const needed = 3 * (slot.endsWith('vw') ? 3.75 * parseFloat(slot) : parseFloat(slot));
  const copies = (attribute(tag, 'srcset') ?? '')
    .split(', ')
    .map((each) => each.split(' '))
    .map(([address = '', width = '']) => ({ address, width: parseInt(width) }));
  return (copies.find((copy) => copy.width >= needed) ?? copies.at(-1))?.address ?? '';
}

// PERF-7 at its hardest: every popular item the data allows, and every photo as
// heavy as one may be. The browser test sees only the light sample drawings
describe('a phone gets under 1 MB of pictures, even at the heaviest', () => {
  type Sized = { file: string; width: number; height: number };

  // One picture for each size, as noise takes a while to make
  const made = new Map<string, Buffer>();
  const popular = ['2', '8', '10', '26', '1', '20', '38', '41'];

  async function heaviest(change: (data: ReturnType<typeof sample>) => void) {
    const data = sample();
    data.home.popularItems = popular;
    change(data);
    const photos: Sized[] = [data.home, ...data.menu, ...data.gallery].map(
      (each) => each.photo,
    );
    for (const { width, height } of photos) {
      const size = `${width}x${height}`;
      if (!made.has(size)) made.set(size, await heavy(width, height));
    }
    return build(data, (folder) => {
      for (const { file, width, height } of photos) {
        const bytes = made.get(`${width}x${height}`) as Buffer;
        writeFileSync(join(folder, '..', file), bytes);
      }
    });
  }
  const weight = (built: Built, html: string) =>
    [...new Set(tags(html).map(chosen))].reduce(
      (sum, address) => sum + built.bytes(address),
      0,
    );

  // The second shape is the most dots a stored photo may have, and the third a
  // tall one, which a frame shows only part of
  test.each([
    ['the sample sizes', undefined],
    ['1600 x 1600', { width: 1600, height: 1600 }],
    ['600 x 1600', { width: 600, height: 1600 }],
  ])(
    'every page, with photos of %s',
    async (_, shape) => {
      const built = await heaviest((data) => {
        for (const { photo } of [data.home, ...data.menu, ...data.gallery]) {
          Object.assign(photo, shape);
        }
      });

      let walls = 0;
      for (const [path, html] of built.pages) {
        expect(weight(built, html), path).toBeLessThanOrEqual(1_000_000);
        if (tags(html).length === 12) {
          // Twelve real, heavy pictures were counted
          expect(weight(built, html), path).toBeGreaterThan(600_000);
          walls++;
        }
      }
      for (const html of [built.home, built.menu]) {
        expect(weight(built, html)).toBeGreaterThan(300_000);
      }
      // Two full pages of the whole gallery, and one of fruit
      expect(walls).toBe(3);
    },
    180_000,
  );

  // Fewer cakes are shown larger, so home could be heavier with them
  test.each([1, 2, 3])(
    'home with %i gallery cakes',
    async (cakes) => {
      const built = await heaviest((data) => {
        data.gallery = data.gallery.slice(0, cakes);
        // The rest of the menu isn't on home, and would only slow the build
        data.menu = data.menu.filter((item: { number: string }) =>
          popular.includes(item.number),
        );
      });

      expect(weight(built, built.home)).toBeGreaterThan(300_000);
      expect(weight(built, built.home)).toBeLessThanOrEqual(1_000_000);
    },
    180_000,
  );
});
