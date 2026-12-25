// The gallery's rules: its groups, pages, addresses and what is next to what
import { describe, expect, test } from 'vitest';
import {
  neighbours,
  cakeAddress,
  groupsOf,
  moreGroups,
  slugOf,
  wallAddress,
  wallPages,
  type Cake,
} from '../src/data/gallery.ts';

const cake = (designNo: number, ...tags: string[]): Cake => ({
  designNo,
  photo: { file: 'photos/a.webp', width: 900, height: 1200, alt: `Cake ${designNo}` },
  description: 'A cake',
  tags,
});
const many = (count: number, ...tags: string[]) =>
  Array.from({ length: count }, (_, i) => cake(i + 1, ...tags));
const numbers = (cakes: Cake[]) => cakes.map((each) => each.designNo);

describe('addresses', () => {
  test.each([
    ['Fruit', 'fruit'],
    ["Children's", 'childrens'],
    ['Children’s', 'childrens'],
    ['Black & white', 'black-white'],
    ['  Café – au lait! ', 'cafe-au-lait'],
    ['2 tiers', '2-tiers'],
    ['生日', ''],
    ['🎂', ''],
  ])('%s becomes "%s"', (tag, slug) => {
    expect(slugOf(tag)).toBe(slug);
  });

  test('the first page of a group has no number', () => {
    const fruit = { name: 'Fruit', slug: 'fruit' };

    expect(wallAddress(null)).toBe('/gallery/');
    expect(wallAddress(null, 3)).toBe('/gallery/3/');
    expect(wallAddress(fruit)).toBe('/gallery/fruit/');
    expect(wallAddress(fruit, 2)).toBe('/gallery/fruit/2/');
    expect(cakeAddress(12)).toBe('/gallery/cake-12/');
  });
});

describe('groups', () => {
  const names = (gallery: Cake[]) => groupsOf(gallery).map((group) => group.name);

  test('are in the agreed order, then any others as they first appear', () => {
    expect(
      names([
        cake(1, 'Wedding', 'Tiered'),
        cake(2, "Children's", 'Chocolate'),
        cake(3, 'Autumn', 'Flowers', 'Fruit', 'Tiered'),
      ]),
    ).toEqual([
      'Fruit',
      'Flowers',
      'Chocolate',
      "Children's",
      'Tiered',
      'Wedding',
      'Autumn',
    ]);
  });

  test('only groups with cakes are listed', () => {
    expect(names([cake(1, 'Tiered'), cake(2), cake(3, 'Fruit')])).toEqual([
      'Fruit',
      'Tiered',
    ]);
    expect(names([cake(1)])).toEqual([]);
    expect(names([])).toEqual([]);
  });
});

describe('pages of 12', () => {
  const lengths = (gallery: Cake[]) =>
    wallPages(gallery).map((page) => [
      page.group?.name ?? 'All',
      page.number,
      page.of,
      page.cakes.length,
    ]);

  test.each([
    [1, [1]],
    [12, [12]],
    [13, [12, 1]],
    [24, [12, 12]],
    [25, [12, 12, 1]],
  ])('%i cakes make pages of %j', (count, expected) => {
    expect(lengths(many(count))).toEqual(
      expected.map((length, i) => ['All', i + 1, expected.length, length]),
    );
  });

  test('an empty gallery still has its first page', () => {
    expect(lengths([])).toEqual([['All', 1, 1, 0]]);
  });

  test('each group has its own pages, holding only its cakes, in gallery order', () => {
    const gallery = [
      ...many(13, 'Fruit'),
      cake(20, 'Tiered', 'Fruit'),
      cake(21, 'Tiered'),
    ];

    expect(lengths(gallery)).toEqual([
      ['All', 1, 2, 12],
      ['All', 2, 2, 3],
      ['Fruit', 1, 2, 12],
      ['Fruit', 2, 2, 2],
      ['Tiered', 1, 1, 2],
    ]);
    const pages = wallPages(gallery);
    expect(numbers(pages[1]?.cakes ?? [])).toEqual([13, 20, 21]);
    expect(numbers(pages[3]?.cakes ?? [])).toEqual([13, 20]);
    expect(numbers(pages[4]?.cakes ?? [])).toEqual([20, 21]);
  });
});

describe('one cake', () => {
  const [first, second, third] = [
    cake(7, 'Fruit', 'Autumn'),
    cake(3, 'Flowers'),
    cake(5, 'Tiered', 'Fruit'),
  ];
  const gallery = [first, second, third];

  test('previous and next follow the whole gallery, and stop at its ends', () => {
    expect(neighbours(gallery, first)).toEqual({ previous: undefined, next: second });
    expect(neighbours(gallery, second)).toEqual({ previous: first, next: third });
    expect(neighbours(gallery, third)).toEqual({ previous: second, next: undefined });
    expect(neighbours([first], first)).toEqual({ previous: undefined, next: undefined });
  });

  test('its groups are offered only if they have another cake', () => {
    const names = (each: Cake) => moreGroups(gallery, each).map((group) => group.name);

    expect(names(first)).toEqual(['Fruit']);
    expect(names(second)).toEqual([]);
    expect(names(third)).toEqual(['Fruit']);
  });
});
