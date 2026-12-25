import { spawnSync } from 'node:child_process';
import { mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join, resolve } from 'node:path';
import { describe, expect, test } from 'vitest';
import { findProblems } from '../src/data/validate.ts';

const web = resolve(import.meta.dirname, '..');
const updatedAt = '2026-12-22T09:00:00Z';
const open = { opens: '11:00', closes: '19:00' };

const item = (number = '1') => ({
  number,
  type: 'baked',
  nameEn: 'Bun',
  nameZh: '餐包',
  pack: 'Pack of 2',
  pricePence: 400,
  pricePer: 'pack',
  allergens: ['gluten'],
  stock: { state: 'in', updatedAt },
  photo: null,
});

const variant = { nameEn: 'Mango', nameZh: '芒果味', pricePence: 700 };
const photo = { file: 'photos/cake-1.webp', width: 800, height: 600, alt: 'A cake' };
const design = { designNo: 1, photo, description: 'Berry cake', tags: ['birthday'] };
const step = { title: 'Choose', text: 'Choose a design.' };

// Small and made up here, so the rule tests don't depend on the sample menu
const good = () => ({
  schemaVersion: 1,
  releaseId: 0,
  publishedAt: updatedAt,
  contact: {
    phone: '01632 960123',
    mobile: '07700 900123',
    address: { lines: ['12 Lantern Row'], town: 'Exampleton', postcode: 'ZZ1 1ZZ' },
    deliveryMessage: 'Please collect from the shop.',
  },
  hours: {
    monday: open,
    tuesday: open,
    wednesday: null,
    thursday: open,
    friday: open,
    saturday: open,
    sunday: open,
  },
  closedDays: [{ date: '2026-12-25', reason: 'Christmas Day' }],
  banner: null,
  home: {
    message: 'Buns and cakes',
    photo: null,
    steps: [step, step, step],
    popularItems: ['1'],
  },
  menu: [item()],
  gallery: [design],
});

/** A good document with one value changed. undefined removes the field. */
function withValue(path: string, value: unknown) {
  const doc = structuredClone(good());
  const keys = path.split('.');
  const last = keys.pop() ?? '';
  let node = doc as unknown as Record<string, unknown>;
  for (const key of keys) node = node[key] as Record<string, unknown>;
  node[last] = value;
  return doc;
}

const problems = (doc: unknown) => findProblems(JSON.stringify(doc)).join('\n');

describe('good data', () => {
  test('the small example passes', () => {
    expect(problems(good())).toBe('');
  });

  test.each([
    ['no allergens at all, once checked', 'menu.0.allergens', []],
    ['allergens not entered', 'menu.0.allergens', null],
    ['one of each weekday closed', 'hours.monday', null],
    ['low stock of 1', 'menu.0.stock', { state: 'low', count: 1, updatedAt }],
    [
      'a back date long past',
      'menu.0.stock',
      { state: 'back', backOn: '2001-01-01', updatedAt },
    ],
    ['a closed day long past', 'closedDays.0.date', '2001-01-01'],
    [
      'a tag that only looks like a cake or a page',
      'gallery.0.tags',
      ['Cake toppers', '2 tiers', 'Overall'],
    ],
    ['a time with an offset', 'publishedAt', '2026-07-01T09:00:00+01:00'],
    [
      'ordinary numbers in text',
      'banner',
      '2 for £11.00 until 2026-12-31, 11:00 to 19:00',
    ],
    ['a fiction number in text', 'banner', 'Call 01632 960999 or +44 (0)7700 900000'],
    ['one with en dashes', 'banner', 'Call 01632\u2013960\u2013999'],
    ['dates with slashes', 'banner', 'Closed 01/01/2027 - 03/01/2027'],
  ])('%s passes', (_, path, value) => {
    expect(problems(withValue(path, value))).toBe('');
  });

  test('a file that starts with a byte order mark passes', () => {
    expect(findProblems(`\uFEFF${JSON.stringify(good())}`)).toEqual([]);
  });

  test('variants in place of a price pass', () => {
    const doc = withValue('menu.0.pricePence', undefined);
    Object.assign(doc.menu[0] as object, { variants: [variant] });
    expect(problems(doc)).toBe('');
  });

  // The first and last number of each range on Ofcom's page for TV and radio drama
  test.each(
    [
      '0113 496 0',
      '0114 496 0',
      '0115 496 0',
      '0116 496 0',
      '0117 496 0',
      '0118 496 0',
      '0121 496 0',
      '0131 496 0',
      '0141 496 0',
      '0151 496 0',
      '0161 496 0',
      '020 7946 0',
      '0191 498 0',
      '028 9649 6',
      '029 2018 0',
      '01632 960',
      '07700 900',
      '08081 570',
      '0909 8790',
      '03069 990',
    ].flatMap((start) => [`${start}000`, `${start}999`]),
  )('%s passes', (phone) => {
    expect(problems(withValue('contact.phone', phone))).toBe('');
  });
});

describe('bad data', () => {
  test.each<[string, string, unknown, RegExp]>([
    ['a missing section', 'contact', undefined, /'contact'/],
    ['a missing allergens field', 'menu.0.allergens', undefined, /'allergens'/],
    ['an unknown field', 'menu.0.cost', 1, /\/menu\/0: .*"cost"/],
    ['another schema version', 'schemaVersion', 2, /\/schemaVersion/],
    ['an unknown allergen', 'menu.0.allergens', ['wheat'], /\/menu\/0\/allergens\/0/],
    ['a repeated allergen', 'menu.0.allergens', ['milk', 'milk'], /\/menu\/0\/allergens/],
    ['a price in pounds', 'menu.0.pricePence', 4.5, /\/menu\/0\/pricePence/],
    ['a free item', 'menu.0.pricePence', 0, /\/menu\/0\/pricePence/],
    ['a price as text', 'menu.0.pricePence', '400', /\/menu\/0\/pricePence/],
    [
      'a price and variants',
      'menu.0.variants',
      [variant],
      /\/menu\/0\/pricePence: .*not allowed/,
    ],
    ['no price and no variants', 'menu.0.pricePence', undefined, /'pricePence'/],
    ['no pricePer', 'menu.0.pricePer', undefined, /'pricePer'/],
    ['no Chinese name', 'menu.0.nameZh', undefined, /'nameZh'/],
    ['a blank name', 'menu.0.nameEn', '  ', /\/menu\/0\/nameEn/],
    ['a name that is too long', 'menu.0.nameEn', 'a'.repeat(101), /\/menu\/0\/nameEn/],
    ['a line break in a name', 'menu.0.nameEn', 'Bun\nBun', /\/menu\/0\/nameEn/],
    [
      'two items with one number',
      'menu',
      [item(), item()],
      /\/menu\/1\/number: .*already/,
    ],
    [
      'a popular item not on the menu',
      'home.popularItems',
      ['99'],
      /\/home\/popularItems\/0/,
    ],
    ['two steps', 'home.steps', [step, step], /\/home\/steps/],
    ['a missing weekday', 'hours.sunday', undefined, /'sunday'/],
    [
      'closing before opening',
      'hours.monday',
      { opens: '19:00', closes: '11:00' },
      /\/hours\/monday/,
    ],
    ['a time that is not 24 hour', 'hours.monday.opens', '7pm', /\/hours\/monday\/opens/],
    [
      'a closed date listed twice',
      'closedDays',
      [
        { date: '2026-12-25', reason: 'Christmas' },
        { date: '2026-12-25', reason: 'Holiday' },
      ],
      /\/closedDays\/1\/date: .*already/,
    ],
    [
      'a date that does not exist',
      'closedDays.0.date',
      '2026-02-30',
      /\/closedDays\/0\/date/,
    ],
    ['a time with no time zone', 'publishedAt', '2026-12-22T09:00:00', /\/publishedAt/],
    ['low stock with no count', 'menu.0.stock', { state: 'low', updatedAt }, /'count'/],
    [
      'low stock of 0',
      'menu.0.stock',
      { state: 'low', count: 0, updatedAt },
      /\/stock\/count/,
    ],
    ['back with no date', 'menu.0.stock', { state: 'back', updatedAt }, /'backOn'/],
    [
      'a count on stock that is not low',
      'menu.0.stock.count',
      3,
      /\/stock\/count: .*not allowed/,
    ],
    ['stock with no update time', 'menu.0.stock.updatedAt', undefined, /'updatedAt'/],
    ['a photo with no description', 'gallery.0.photo.alt', undefined, /'alt'/],
    ['a photo outside its folder', 'gallery.0.photo.file', '../x.webp', /\/photo\/file/],
    [
      'two designs with one number',
      'gallery',
      [design, design],
      /\/gallery\/1\/designNo: .*already/,
    ],
    [
      'two tags that would share an address',
      'gallery',
      [design, { ...design, designNo: 2, tags: ['Birthday'] }],
      /\/gallery\/1\/tags\/0: .*"Birthday".*"birthday"/,
    ],
    [
      'the same on one cake',
      'gallery.0.tags',
      ["Children's", 'Childrens'],
      /\/gallery\/0\/tags\/1: .*"Childrens".*"Children's"/,
    ],
    ["a tag like a page's address", 'gallery.0.tags', ['2'], /\/tags\/0: "2".*address/],
    [
      "a tag like a cake's address",
      'gallery.0.tags',
      ['Cake 12'],
      /\/tags\/0: "Cake 12".*address/,
    ],
    ['a tag like the whole gallery', 'gallery.0.tags', ['All'], /\/tags\/0: "All"/],
    ['a tag that makes no address', 'gallery.0.tags', ['生日'], /\/tags\/0: "生日"/],
    // 01632 961000 is outside the fiction block, and no area uses 01632
    [
      'a phone number outside the ranges',
      'contact.phone',
      '01632 961000',
      /\/contact\/phone: .*Ofcom/,
    ],
    [
      'a mobile outside the ranges',
      'contact.mobile',
      '01632 959999',
      /\/contact\/mobile: .*Ofcom/,
    ],
    [
      'a phone number with words',
      'contact.phone',
      '01632 960123 (shop)',
      /\/contact\/phone/,
    ],
    [
      'a postcode that could be real',
      'contact.address.postcode',
      'XX1 1XX',
      /\/postcode: .*ZZ/,
    ],
    [
      'such a number in a banner',
      'banner',
      'Call 01632 961000 today',
      /\/banner: .*Ofcom/,
    ],
    ['one written with +44', 'banner', '+44 1632 961000', /\/banner: .*Ofcom/],
    [
      'one with hyphens',
      'home.steps.0.text',
      'Ring 01632-961-000.',
      /\/home\/steps\/0\/text: .*Ofcom/,
    ],
    [
      'one in full-width digits',
      'banner',
      '０１６３２ ９６１０００',
      /\/banner: .*Ofcom/,
    ],
    ['one with en dashes', 'banner', '01632\u2013961\u2013000', /\/banner: .*Ofcom/],
    [
      'one with non-breaking hyphens',
      'banner',
      '01632\u2011961\u2011000',
      /\/banner: .*Ofcom/,
    ],
    ['one with minus signs', 'banner', '01632\u2212961\u2212000', /\/banner: .*Ofcom/],
    ['one with slashes', 'banner', '01632/961/000', /\/banner: .*Ofcom/],
    ['one after a date', 'banner', '01/01/2027 01632/961/000', /\/banner: .*Ofcom/],
    ['one with hidden spaces', 'banner', '01632\u200B961\u2060000', /\/banner: .*Ofcom/],
    ['a postcode with a hidden space', 'banner', 'At XX1\u200B1XX', /\/banner: .*ZZ/],
    [
      'such a postcode in text',
      'contact.deliveryMessage',
      'Visit xx1 1xx',
      /\/deliveryMessage: .*ZZ/,
    ],
  ])('rejects %s', (_, path, value, expected) => {
    expect(problems(withValue(path, value))).toMatch(expected);
  });

  test.each([
    ['a weekday', '"monday":', '"monday":null,"monday":'],
    ['any other field', '"allergens":', '"allergens":["milk"],"allergens":'],
  ])('rejects %s written twice', (_, find, replacement) => {
    const text = JSON.stringify(good()).replace(find, replacement);
    expect(findProblems(text).join('\n')).toMatch(/twice/);
  });

  test('rejects text that is not JSON', () => {
    expect(findProblems('{').join('\n')).toMatch(/not valid JSON/);
  });

  test('stops the build', () => {
    const folder = mkdtempSync(join(tmpdir(), 'bad-site-'));
    try {
      const file = join(folder, 'site.json');
      writeFileSync(file, JSON.stringify(withValue('contact.phone', '01632 961000')));
      const env: NodeJS.ProcessEnv = { ...process.env, SITE_JSON: file };
      delete env.NODE_ENV;
      delete env.VITEST;
      const build = spawnSync(
        process.execPath,
        ['node_modules/astro/bin/astro.mjs', 'build', '--outDir', join(folder, 'dist')],
        { cwd: web, env, encoding: 'utf8' },
      );

      expect(build.status).not.toBe(0);
      expect(build.stdout + build.stderr).toMatch(/\/contact\/phone: .*Ofcom/);
    } finally {
      rmSync(folder, { recursive: true, force: true });
    }
  }, 60_000);
});

describe('sample data', () => {
  type Item = {
    number: string;
    nameEn: string;
    nameZh: string;
    pack: string;
    pricePence?: number;
    pricePer: string;
    variants?: { nameEn: string; pricePence: number }[];
    allergens: string[] | null;
    stock: { state: string };
  };

  const text = () => readFileSync(resolve(web, '../shared/sample-site.json'), 'utf8');
  const sample = () => JSON.parse(text());
  const menu = (): Item[] => sample().menu;
  const find = (number: string) => menu().find((entry) => entry.number === number);

  test('passes every check', () => {
    expect(findProblems(text())).toEqual([]);
  });

  // Copied by hand from the leaflet notes: number, pack, price in pence
  test('has the leaflet menu, packs and prices', () => {
    const leaflet = `
      1|Pack of 2|400   2|Pack of 2|400   2A|Pack of 5|550  3|Pack of 2|400
      4|Pack of 2|400   5|Pack of 2|360   6|Pack of 2|360   7|Pack of 2|360
      8|Pack of 2|350   9|Pack of 2|360   10|Box of 4|520   11|Box of 4|420
      12|Box of 4|420   13|Box of 2|400   14|Box of 2|400   15|Pack of 5|480
      16|Pack of 5|450  17|Each|220       18|Pack of 2|550  20|Pack of 2|400
      21|Pack of 4|500  22|Pack of 4|460  23|Pack of 4|500  24|Pack of 4|500
      25|Pack of 5|450  26|Pack of 4|500  27|Pack of 2|360  28|Pack of 6|300
      29|Pack of 5|450  30|Pack of 5|450  31|Pack of 5|450  32|Pack of 4|500
      38|Pack of 2|280  41|Box of 6|230   44|Each|-`;

    const got = menu().map((i) => `${i.number}|${i.pack}|${i.pricePence ?? '-'}`);
    expect(got).toEqual(leaflet.trim().split(/\s{2,}/));
  });

  test('prices single things by the item', () => {
    const perItem = menu().filter((entry) => entry.pricePer === 'item');
    expect(perItem.map((entry) => entry.number)).toEqual(['17', '41', '44']);
  });

  test('has seven Swiss roll flavours at their own prices', () => {
    const got = find('44')?.variants?.map((v) => `${v.nameEn} ${v.pricePence}`);
    expect(got).toEqual([
      'Vanilla 700',
      'Mango 700',
      'Coffee 700',
      'Strawberry 700',
      'Pandan 700',
      'Chestnut 800',
      'Durian 1000',
    ]);
  });

  test('uses the agreed names', () => {
    expect(find('1')?.nameEn).toBe('Sausage Cheese Bun');
    expect(find('2A')?.nameZh).toBe('迷你菠蘿叉燒包');
    expect(find('15')?.nameZh).toBe('迷你菠蘿奶王包');
    expect(find('16')?.nameZh).toBe('迷你奶王包');
    expect(find('18')?.nameZh).toBe('香蔥肉鬆麵包卷');
    expect(text()).not.toMatch(/spam|米妮|迷妮|面包|\(\?\)/i);
  });

  test('has believable example allergens', () => {
    const entered = menu().flatMap((entry) => (entry.allergens ? [entry.allergens] : []));
    // Everything on this menu is made with wheat
    for (const allergens of entered) expect(allergens).toContain('gluten');
    expect(entered.length).toBeLessThan(menu().length);
    expect(find('23')?.allergens).toContain('crustaceans');
    expect(find('25')?.allergens).toContain('sesame');
    expect(find('44')?.allergens).toEqual(
      expect.arrayContaining(['gluten', 'eggs', 'milk']),
    );
  });

  test('shows every stock state', () => {
    const states = new Set(menu().map((entry) => entry.stock.state));
    expect([...states].sort()).toEqual(['back', 'in', 'low', 'out']);
  });

  test('has the agreed shop details', () => {
    const data = sample();
    const late = { opens: '11:00', closes: '19:00' };
    expect(data.hours).toEqual({
      monday: late,
      tuesday: { opens: '11:00', closes: '18:00' },
      wednesday: null,
      thursday: late,
      friday: late,
      saturday: late,
      sunday: late,
    });
    expect(data.contact.phone).toBe('01632 960123');
    expect(data.contact.mobile).toBe('07700 900123');
    expect(data.contact.address).toEqual({
      lines: ['12 Lantern Row'],
      town: 'Exampleton',
      postcode: 'ZZ1 1ZZ',
    });
    expect(data.home.popularItems).toEqual(['8', '10', '27', '32']);
    expect(data.closedDays.map((day: { date: string }) => day.date)).toEqual([
      '2026-12-25',
      '2026-12-26',
      '2027-01-01',
    ]);
    // Enough for three pages of 12
    expect(data.gallery.map((design: { designNo: number }) => design.designNo)).toEqual(
      Array.from({ length: 27 }, (_, i) => i + 1),
    );
  });

  test('has the agreed gallery groups, one of them over a page long', () => {
    const cakes: { tags: string[]; description: string; photo: { alt: string } }[] =
      sample().gallery;
    const inGroup = (tag: string) => cakes.filter((cake) => cake.tags.includes(tag));

    expect(new Set(cakes.flatMap((cake) => cake.tags))).toEqual(
      new Set(['Fruit', 'Flowers', 'Chocolate', "Children's", 'Tiered']),
    );
    expect(cakes[0]?.tags).toEqual(['Fruit']);
    expect(inGroup('Fruit').length).toBeGreaterThan(12);
    for (const { photo } of cakes) expect(photo.alt).toMatch(/^Placeholder drawing of /);
    // A link is named by its picture, so no two may be the same
    expect(new Set(cakes.map((cake) => cake.photo.alt)).size).toBe(cakes.length);
    expect(new Set(cakes.map((cake) => cake.description)).size).toBe(cakes.length);
  });
});
