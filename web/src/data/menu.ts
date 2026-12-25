// The parts of the menu, in the order they are shown, with the leaflet's Chinese
// headings
import schema from '../../../shared/site.schema.json' with { type: 'json' };
import type { Site } from './site.ts';

export const menuSections = [
  { type: 'baked', title: 'Baked buns', titleZh: '餐包類' },
  { type: 'steamed', title: 'Steamed buns', titleZh: '蒸包類' },
  { type: 'cake', title: 'Cakes', titleZh: undefined },
] as const;

/** The parts that have something in them, with their items in the data's order. The
 * menu page and its PDF both show these */
export const menuParts = (menu: Site['menu']) =>
  menuSections
    .map((section) => ({
      ...section,
      items: menu.filter((item) => item.type === section.type),
    }))
    .filter((section) => section.items.length);

/** The PDF's name in the build. astro.config.mjs deletes an old one by it */
export const MENU_PDF = 'rose-and-steam-menu.pdf';

// The 14 the data may name, in the order the schema lists them
export const allergenNames: readonly string[] =
  schema.$defs.menuItem.properties.allergens.items.enum;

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
