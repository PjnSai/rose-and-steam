// Which photos the pages show, and how wide each smaller copy is. The pages and
// the files made for them both ask here, so they can't disagree.
import type { Photo, Site } from './site.ts';

// "sizes" tells the browser how much room the layout in global.css gives
export const kinds = {
  hero: { widths: [640, 960, 1280, 1600], sizes: '100vw' },
  // Home may have eight of these, so their widest is kept down: with 720 a phone
  // could pass PERF-7's 1 MB
  card: {
    widths: [360, 540],
    sizes: '(min-width: 1160px) 544px, (min-width: 808px) 50vw, 100vw',
  },
  band: { widths: [480, 720, 960], sizes: '(min-width: 800px) 540px, 100vw' },
  strip: { widths: [240, 360, 720], sizes: '(min-width: 1160px) 362px, 33vw' },
  thumb: { widths: [96, 192, 288], sizes: '72px' },
} as const;

export type Kind = keyof typeof kinds;

/** The widths to make. A small photo is never enlarged */
export const copyWidths = (kind: Kind, original: number): number[] => [
  ...new Set(kinds[kind].widths.map((width) => Math.min(width, original))),
];

/** In the order the popular list has them. The loader has checked each is on the menu */
export const popularItems = (site: Site): Site['menu'] =>
  site.home.popularItems.flatMap((number) =>
    site.menu.filter((item) => item.number === number),
  );

/** For the top of the menu: the first three popular items that have a photo */
export const stripPhotos = (site: Site): Photo[] =>
  popularItems(site)
    .flatMap((item) => (item.photo ? [item.photo] : []))
    .slice(0, 3);

/** For home's custom cakes band */
export const bandPhoto = (site: Site): Photo | null => site.gallery[0]?.photo ?? null;

/** Every photo a page shows, with what it is shown as */
export function picturesUsed(site: Site): { photo: Photo; kind: Kind }[] {
  const use = (kind: Kind, photos: (Photo | null)[]) =>
    photos.flatMap((photo) => (photo ? [{ photo, kind }] : []));
  return [
    ...use('hero', [site.home.photo]),
    ...use(
      'card',
      popularItems(site).map((item) => item.photo),
    ),
    ...use('band', [bandPhoto(site)]),
    ...use('strip', stripPhotos(site)),
    ...use(
      'thumb',
      site.menu.map((item) => item.photo),
    ),
  ];
}
