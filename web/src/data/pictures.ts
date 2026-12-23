// Which photos the pages show, and how wide each smaller copy is. The pages and
// the files made for them both ask here, so they can't disagree.
import type { Photo, Site } from './site.ts';

type Shown = {
  widths: number[];
  // Tells the browser how much room the layout in global.css gives
  sizes: string;
  // How tall a copy may be for each 1 of its width, least and most. What is outside
  // is cut off at build, as the frame would hide it anyway
  tall?: [number, number];
};

// The last of the "sizes" is for a phone, which must stay under PERF-7's 1 MB
export const kinds = {
  hero: { widths: [640, 960, 1280, 1600], sizes: '100vw', tall: [0, 0.75] },
  // Home may have eight of these, so their widest is kept down: with 720 a phone
  // could pass PERF-7's 1 MB
  card: {
    widths: [360, 540],
    sizes: '(min-width: 1160px) 544px, (min-width: 808px) 50vw, 100vw',
    tall: [0, 0.75],
  },
  band: {
    widths: [480, 720, 960],
    sizes: '(min-width: 800px) 540px, 100vw',
    tall: [0, 0.75],
  },
  // Home's row of three cakes, and the same row when there is only one
  next: {
    widths: [240, 364, 720],
    sizes: '(min-width: 1160px) 363px, 27vw',
    tall: [1.25, 1.25],
  },
  alone: {
    widths: [540, 1104],
    sizes: '(min-width: 800px) 1104px, 180px',
    tall: [0, 0.75],
  },
  strip: {
    widths: [240, 360, 720],
    sizes: '(min-width: 1160px) 362px, 33vw',
    tall: [0, 0.75],
  },
  thumb: {
    widths: [96, 192, 288],
    sizes: '(min-width: 480px) 72px, 56px',
    tall: [0, 1],
  },
  // Twelve to a page. A phone is told it has less room than it has, so it takes the
  // 540: twelve of the next size up could pass 1 MB
  wall: {
    widths: [540, 800],
    sizes: '(min-width: 1000px) 34vw, (min-width: 600px) 50vw, 180px',
    tall: [1.25, 1.25],
  },
  // On its own page, where all of the photo shows
  cake: {
    widths: [480, 800, 1200],
    sizes: '(min-width: 1160px) 634px, (min-width: 800px) 55vw, 100vw',
  },
} satisfies Record<string, Shown>;

export type Kind = keyof typeof kinds;

/** The widths to make. A small photo is never enlarged */
export const copyWidths = (kind: Kind, original: number): number[] => [
  ...new Set(kinds[kind].widths.map((width) => Math.min(width, original))),
];

export type Size = { width: number; height: number };

/** The size of each copy, once cut to its frame */
export function copySizes(kind: Kind, photo: Size): Size[] {
  const [least, most] = (kinds[kind] as Shown).tall ?? [0, Infinity];
  const tall = Math.min(Math.max(photo.height / photo.width, least), most);
  // A photo wider than the frame loses its sides
  const usable = Math.min(photo.width, Math.floor(photo.height / tall));
  return copyWidths(kind, usable).map((width) => ({
    width,
    height: Math.round(width * tall),
  }));
}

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

/** For the row under it */
export const nextCakes = (site: Site): Site['gallery'] => site.gallery.slice(1, 4);

/** Fewer cakes fill the same row, so each is shown wider */
export const nextKind = (count: number): Kind =>
  count > 2 ? 'next' : count === 2 ? 'card' : 'alone';

/** Every photo a page shows, with what it is shown as */
export function picturesUsed(site: Site): { photo: Photo; kind: Kind }[] {
  const use = (kind: Kind, photos: (Photo | null)[]) =>
    photos.flatMap((photo) => (photo ? [{ photo, kind }] : []));
  const photosOf = (shown: { photo: Photo | null }[]) => shown.map(({ photo }) => photo);
  return [
    ...use('hero', [site.home.photo]),
    ...use('card', photosOf(popularItems(site))),
    ...use('band', [bandPhoto(site)]),
    ...use(nextKind(nextCakes(site).length), photosOf(nextCakes(site))),
    ...use('wall', photosOf(site.gallery)),
    ...use('cake', photosOf(site.gallery)),
    ...use('strip', stripPhotos(site)),
    ...use('thumb', photosOf(site.menu)),
  ];
}
