// The gallery's groups, pages and addresses. Groups come from the tags in the data.
import { GALLERY_PAGE } from '../../limits.ts';
import type { Site } from './site.ts';

export type Cake = Site['gallery'][number];
export type Group = { name: string; slug: string };
/** One page of the photo wall. With no group it is part of the whole gallery */
export type WallPage = {
  group: Group | null;
  number: number;
  of: number;
  cakes: Cake[];
};

// These come first, in this order. Any other tag follows as it first appears
const usual = ['Fruit', 'Flowers', 'Chocolate', "Children's", 'Tiered'];

/** The part of an address made from a tag: "Children's" gives "childrens" */
export const slugOf = (tag: string): string =>
  tag
    .normalize('NFKD')
    .replace(/[\p{M}'’]/gu, '')
    .toLowerCase()
    .replace(/[^a-z0-9]+/g, '-')
    .replace(/^-|-$/g, '');

/** Why a group can't have this address, if it can't */
export function slugProblem(slug: string): string | undefined {
  if (!slug) return 'has no letters a to z or numbers to make an address from';
  // A page's number, a cake's own page, and the name of the whole gallery
  if (/^(\d+|cake-\d+|all)$/.test(slug)) return 'clashes with another gallery address';
}

export const cakeAddress = (designNo: number): string => `/gallery/cake-${designNo}/`;

export const wallAddress = (group: Group | null, page = 1): string =>
  `/gallery/${group ? `${group.slug}/` : ''}${page > 1 ? `${page}/` : ''}`;

export function groupsOf(gallery: Cake[]): Group[] {
  const tags = new Set(gallery.flatMap((cake) => cake.tags));
  const first = usual.filter((name) => tags.has(name));
  return [...new Set([...first, ...tags])].map((name) => ({ name, slug: slugOf(name) }));
}

const inGroup = (gallery: Cake[], { name }: Group) =>
  gallery.filter((cake) => cake.tags.includes(name));

/** Every page of the wall: the whole gallery first, then each group */
export function wallPages(gallery: Cake[]): WallPage[] {
  return [null, ...groupsOf(gallery)].flatMap((group) => {
    const cakes = group ? inGroup(gallery, group) : gallery;
    const of = Math.max(1, Math.ceil(cakes.length / GALLERY_PAGE));
    return Array.from({ length: of }, (_, i) => ({
      group,
      number: i + 1,
      of,
      cakes: cakes.slice(i * GALLERY_PAGE, (i + 1) * GALLERY_PAGE),
    }));
  });
}

/** The cakes before and after one, in the order of the whole gallery */
export function neighbours(
  gallery: Cake[],
  cake: Cake,
): { previous: Cake | undefined; next: Cake | undefined } {
  const at = gallery.indexOf(cake);
  return { previous: gallery[at - 1], next: gallery[at + 1] };
}

/** The cake's own groups, leaving out any where it is the only one */
export const moreGroups = (gallery: Cake[], cake: Cake): Group[] =>
  groupsOf([cake]).filter((group) => inGroup(gallery, group).length > 1);
