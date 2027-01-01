// How times, money, stock and allergens are written, and the loader the pages
// read the data through
import { readFileSync } from 'node:fs';
import { resolve } from 'node:path';
import { describe, expect, test } from 'vitest';
import {
  allergenText,
  clock,
  fileSize,
  pounds,
  priceOf,
  publishedLabel,
  stockLabel,
  updatedLabel,
} from '../src/data/format.ts';
import { parseSite } from '../src/data/site.ts';

describe('times', () => {
  test.each([
    ['00:00', '12am'],
    ['09:00', '9am'],
    ['09:30', '9:30am'],
    ['12:00', '12pm'],
    ['12:05', '12:05pm'],
    ['19:00', '7pm'],
    ['23:59', '11:59pm'],
  ])('%s is written %s', (time, written) => {
    expect(clock(time)).toBe(written);
  });
});

describe('money', () => {
  test.each([
    [5, '£0.05'],
    [230, '£2.30'],
    [400, '£4.00'],
    [100000, '£1000.00'],
  ])('%i pence is %s', (pence, written) => {
    expect(pounds(pence)).toBe(written);
  });

  const variants = [{ pricePence: 1000 }, { pricePence: 700 }, { pricePence: 800 }];

  test.each([
    ['a pack price', { pack: 'Pack of 2', pricePer: 'pack', pricePence: 400 }, '£4.00'],
    [
      'a price each in a box',
      { pack: 'Box of 6', pricePer: 'item', pricePence: 230 },
      '£2.30 each, £13.80 a box',
    ],
    [
      // 1.15 x 3 is 3.4499999999999997 in fractions
      'a box total in whole pence',
      { pack: 'Box of 3', pricePer: 'item', pricePence: 115 },
      '£1.15 each, £3.45 a box',
    ],
    [
      'a box of twelve',
      { pack: 'Box of 12', pricePer: 'item', pricePence: 205 },
      '£2.05 each, £24.60 a box',
    ],
    [
      'no total for a box priced whole',
      { pack: 'Box of 4', pricePer: 'pack', pricePence: 520 },
      '£5.20',
    ],
    [
      'no total for a box with several prices',
      { pack: 'Box of 6', pricePer: 'item', variants },
      'From £7.00 each',
    ],
    ['no "each" twice', { pack: 'Each', pricePer: 'item', pricePence: 220 }, '£2.20'],
    [
      'the lowest of several prices',
      { pack: 'Each', pricePer: 'item', variants },
      'From £7.00',
    ],
  ] as const)('%s', (_name, item, written) => {
    expect(priceOf(item)).toBe(written);
  });

  test.each([
    'Pack of 6',
    'Box',
    'Box of six',
    'Box of 0',
    'Box of 06',
    'Box of -6',
    'Box of 6.5',
    'Box of 1e3',
    'Box of 6 or 12',
    'Large Box of 6',
    'box of 6',
    'Box of  6',
    'Box of 6 ',
    'Box of 99999999999999999999',
  ])('no total is guessed from "%s"', (pack) => {
    expect(priceOf({ pack, pricePer: 'item', pricePence: 230 })).toBe('£2.30 each');
  });
});

describe('stock', () => {
  // 28 December 2026 is a Monday and 28 March 2027 a Sunday
  test.each([
    [{ state: 'in' }, 'In stock'],
    [{ state: 'low', count: 3 }, 'Only 3 left'],
    [{ state: 'low', count: 1 }, 'Only 1 left'],
    [{ state: 'out' }, 'Sold out'],
    [{ state: 'back', backOn: '2026-12-28' }, 'Back on Monday 28 December'],
    [{ state: 'back', backOn: '2027-03-28' }, 'Back on Sunday 28 March'],
  ] as const)('%o is written "%s"', (stock, written) => {
    expect(stockLabel(stock)).toBe(written);
  });

  // UK clocks go forward at 01:00 UTC on 29 March 2026 and back on 25 October
  test.each([
    ['2026-12-22T09:00:00Z', '22 Dec 2026, 9am'],
    ['2026-03-29T00:59:00Z', '29 Mar 2026, 12:59am'],
    ['2026-03-29T01:00:00Z', '29 Mar 2026, 2am'],
    ['2026-10-25T00:30:00Z', '25 Oct 2026, 1:30am'],
    ['2026-10-25T01:30:00Z', '25 Oct 2026, 1:30am'],
    ['2026-06-30T23:30:00Z', '1 Jul 2026, 12:30am'],
    ['2026-09-01T12:05:59.999Z', '1 Sep 2026, 1:05pm'],
    ['2026-12-31T23:59:00-05:00', '1 Jan 2027, 4:59am'],
  ])('%s was updated at %s in the UK', (time, written) => {
    expect(updatedLabel(time)).toBe(written);
  });
});

describe('the menu PDF', () => {
  // The day in the UK, which is an hour ahead of UTC in summer
  test.each([
    ['2026-12-22T09:00:00Z', '22 December 2026'],
    ['2026-06-30T23:30:00Z', '1 July 2026'],
    ['2026-12-31T23:59:59Z', '31 December 2026'],
    ['2026-12-31T23:59:00-05:00', '1 January 2027'],
  ])('%s was published on %s', (time, written) => {
    expect(publishedLabel(time)).toBe(written);
  });

  // Rounded up, so a download is never larger than it says
  test.each([
    [1, '1 KB'],
    [85_000, '85 KB'],
    [85_001, '86 KB'],
    [999_000, '999 KB'],
    [999_001, '1 MB'],
    [1_000_001, '1.1 MB'],
    [2_340_000, '2.4 MB'],
  ])('%i bytes is %s', (bytes, written) => {
    expect(fileSize(bytes)).toBe(written);
  });
});

describe('allergens', () => {
  test.each([
    ['not entered', null, 'not known'],
    ['entered as none', [], 'none of the 14'],
    ['a list', ['gluten', 'eggs', 'tree-nuts'], 'gluten, eggs, tree nuts'],
  ] as const)('%s', (_name, allergens, written) => {
    expect(allergenText(allergens)).toBe(written);
  });
});

describe('the loader', () => {
  const text = readFileSync(
    resolve(import.meta.dirname, '../../shared/sample-site.json'),
    'utf8',
  );

  test('gives back good data, with or without the Windows mark', () => {
    for (const file of [text, `\uFEFF${text}`]) {
      expect(parseSite(file).contact.phone).toBe('01632 960123');
    }
  });

  test.each([
    ['a real phone number', text.replace('01632 960123', '01632 961000'), /Ofcom/],
    ['a missing section', '{"schemaVersion":1}', /contact/],
    ['a field written twice', '{"menu":[],"menu":[]}', /written twice/],
    ['text that is not JSON', 'not json', /not valid JSON/],
    ['an empty file', '', /not valid JSON/],
  ])('refuses %s', (_name, file, message) => {
    expect(() => parseSite(file)).toThrow(message);
  });
});
