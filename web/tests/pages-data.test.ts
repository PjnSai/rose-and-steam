// PAGE-3: hours, phone numbers and address come from one place, so a change to
// the data shows on both pages. These are real builds, read as a visitor would.
import { spawnSync } from 'node:child_process';
import { existsSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join, resolve } from 'node:path';
import { beforeAll, describe, expect, test } from 'vitest';

const web = resolve(import.meta.dirname, '..');
const sample = () =>
  JSON.parse(readFileSync(resolve(web, '../shared/sample-site.json'), 'utf8'));

type Built = { home: string; contact: string; homeText: string; contactText: string };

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
    return {
      home,
      contact,
      homeText: visibleText(home),
      contactText: visibleText(contact),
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

let original: Built;
let changed: Built;
let bare: Built;

beforeAll(() => {
  original = build(sample());
  changed = build(changedData());
  const nothingPopular = sample();
  nothingPopular.home.popularItems = [];
  bare = build(nothingPopular);
}, 180_000);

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
    expect(changed.homeText).toMatch(
      /44 Swiss Roll 瑞士卷 Each From £7\.00 41 Cup Cake 奶油紙杯蛋糕 Box of 6 £2\.30 each 1 Sausage Cheese Bun 芝士腸餐包 Pack of 2 £4\.00/,
    );
    expect(changed.homeText).not.toContain('Roast Pork Bun');
  });

  test('with no popular items there is no empty section', () => {
    expect(original.homeText).toContain('Popular items');
    expect(bare.homeText).toContain('Opening hours');
    expect(bare.homeText).not.toContain('Popular items');
  });
});
