import { describe, expect, test } from 'vitest';
import { allergensFrom, filterSummary, isShown } from '../src/data/filter.ts';
import { allergenNames } from '../src/data/menu.ts';

// The 14 allergens UK food labels must name, typed out here
const fourteen = [
  'celery',
  'gluten',
  'crustaceans',
  'eggs',
  'fish',
  'lupin',
  'milk',
  'molluscs',
  'mustard',
  'peanuts',
  'sesame',
  'soya',
  'sulphites',
  'tree-nuts',
];
const types = ['', 'baked', 'steamed', 'cake'];

// Every way of choosing at least one of the 14: 16,383 of them
const combinations = Array.from({ length: 2 ** 14 - 1 }, (_, i) =>
  fourteen.filter((_name, bit) => (i + 1) & (1 << bit)),
);

const bun = { type: 'baked', allergens: ['gluten', 'milk'] };
const plain = { type: 'steamed', allergens: [] };
const unknown = { type: 'cake', allergens: null };

test('there is a button for each of the 14 allergens', () => {
  expect([...allergenNames]).toEqual(fourteen);
});

describe('which items are shown', () => {
  test('with nothing chosen, all of them, known or not', () => {
    for (const item of [bun, plain, unknown]) {
      expect(isShown(item, { type: '', excluded: [] })).toBe(true);
    }
  });

  test('a type keeps only that part of the menu', () => {
    expect(isShown(bun, { type: 'baked', excluded: [] })).toBe(true);
    expect(isShown(bun, { type: 'cake', excluded: [] })).toBe(false);
    expect(isShown(unknown, { type: 'cake', excluded: [] })).toBe(true);
    expect(isShown(unknown, { type: 'baked', excluded: [] })).toBe(false);
  });

  test('a left-out allergen hides what has it, and only that', () => {
    expect(isShown(bun, { type: '', excluded: ['milk'] })).toBe(false);
    expect(isShown(bun, { type: '', excluded: ['eggs'] })).toBe(true);
    expect(isShown(bun, { type: '', excluded: ['eggs', 'soya'] })).toBe(true);
    // One match among several is enough, wherever it comes
    expect(isShown(bun, { type: '', excluded: ['eggs', 'milk'] })).toBe(false);
    expect(isShown(bun, { type: '', excluded: ['gluten', 'eggs'] })).toBe(false);
  });

  test('an item entered as having none of the 14 is never hidden by one', () => {
    for (const excluded of combinations) {
      expect(isShown(plain, { type: '', excluded })).toBe(true);
    }
  });

  test('allergens not entered are never free from anything, in any combination', () => {
    let tried = 0;
    const wronglyShown: string[] = [];
    for (const type of types) {
      for (const excluded of combinations) {
        tried++;
        if (isShown(unknown, { type, excluded }))
          wronglyShown.push(`${type}: ${excluded}`);
      }
    }
    expect(tried).toBe(4 * 16_383);
    expect(wronglyShown.slice(0, 5)).toEqual([]);
  });
});

describe('what a row on the page says about its allergens', () => {
  test('nothing written means not entered, never none', () => {
    expect(allergensFrom(undefined)).toBeNull();
  });

  test('empty means none, and names are split apart', () => {
    expect(allergensFrom('')).toEqual([]);
    expect(allergensFrom('milk')).toEqual(['milk']);
    expect(allergensFrom('gluten tree-nuts')).toEqual(['gluten', 'tree-nuts']);
  });
});

describe('the line saying what is shown', () => {
  const summary = (
    shown: number,
    unknownHidden: number,
    excluded: string[],
    total = 35,
  ) => filterSummary({ shown, total, unknown: unknownHidden }, excluded);

  test('with nothing chosen', () => {
    expect(summary(35, 0, [])).toBe('Showing all 35 items.');
    expect(summary(1, 0, [], 1)).toBe('Showing all 1 item.');
  });

  test('with a type chosen', () => {
    expect(summary(13, 0, [])).toBe('Showing 13 of 35 items.');
  });

  test('names what is left out, and says why unknown items have gone', () => {
    expect(summary(12, 3, ['milk'])).toBe(
      'Showing 12 of 35 items. Leaving out anything with milk. ' +
        '3 items are hidden because their allergens are not known.',
    );
    expect(summary(15, 1, ['sesame', 'soya'])).toBe(
      'Showing 15 of 35 items. Leaving out anything with sesame or soya. ' +
        '1 item is hidden because its allergens are not known.',
    );
    expect(summary(3, 0, ['eggs', 'milk', 'tree-nuts'])).toBe(
      'Showing 3 of 35 items. Leaving out anything with eggs, milk or tree nuts.',
    );
  });

  test('when nothing matches', () => {
    expect(summary(0, 3, ['gluten'])).toBe(
      'No items match. Leaving out anything with gluten. ' +
        '3 items are hidden because their allergens are not known. ' +
        'Choose fewer allergens to see more.',
    );
    expect(summary(0, 0, ['milk'])).toBe(
      'No items match. Leaving out anything with milk. ' +
        'Choose fewer allergens to see more.',
    );
    // With none left out, fewer allergens would not help
    expect(summary(0, 0, [])).toBe('No items match.');
  });
});
