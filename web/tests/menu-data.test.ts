// The parts of the menu, and which Chinese characters its font has to hold
import { describe, expect, test } from 'vitest';
import { chineseCharacters, menuSections } from '../src/data/menu.ts';

const sorted = (text: string) => [...text].sort();

describe('the menu', () => {
  test('has baked buns, steamed buns then cakes', () => {
    expect(menuSections.map(({ type, title }) => [type, title])).toEqual([
      ['baked', 'Baked buns'],
      ['steamed', 'Steamed buns'],
      ['cake', 'Cakes'],
    ]);
  });

  test('its font holds each character once: names, variants and headings', () => {
    const found = chineseCharacters([
      { type: 'baked', nameZh: '叉燒包' },
      { type: 'steamed', nameZh: '燒味', variants: undefined },
      {
        type: 'cake',
        nameZh: '卷',
        variants: [{ nameEn: 'A', nameZh: '原味', pricePence: 1 }],
      },
    ]);
    expect(sorted(found)).toEqual(sorted('餐包類蒸叉燒味卷原'));
  });

  test('a heading that is not shown adds nothing', () => {
    const found = chineseCharacters([{ type: 'baked', nameZh: '叉燒' }]);
    expect(sorted(found)).toEqual(sorted('餐包類叉燒'));
  });

  test('an empty menu needs no characters', () => {
    expect(chineseCharacters([])).toBe('');
  });
});
