// The parts of the menu, in the order they are shown, with the leaflet's Chinese
// headings
import type { Site } from './site.ts';

export const menuSections = [
  { type: 'baked', title: 'Baked buns', titleZh: '餐包類' },
  { type: 'steamed', title: 'Steamed buns', titleZh: '蒸包類' },
  { type: 'cake', title: 'Cakes', titleZh: undefined },
] as const;

type Named = Pick<Site['menu'][number], 'type' | 'nameZh' | 'variants'>;

/** Every Chinese character the site shows, once each. The font holds only these */
export function chineseCharacters(menu: Named[]): string {
  const headings = menuSections
    .filter((section) => menu.some((item) => item.type === section.type))
    .map((section) => section.titleZh);
  const names = menu.flatMap((item) => [
    item.nameZh,
    ...(item.variants ?? []).map((variant) => variant.nameZh),
  ]);
  return [...new Set([...headings, ...names].join(''))].join('');
}
