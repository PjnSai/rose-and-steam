// How times and money are written, and the loader the pages read the data through
import { readFileSync } from 'node:fs';
import { resolve } from 'node:path';
import { describe, expect, test } from 'vitest';
import { clock, pounds, priceOf } from '../src/data/format.ts';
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
      '£2.30 each',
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
