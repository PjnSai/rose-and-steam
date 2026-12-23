// Reads the text of a site.json and refuses it unless every check passes. The
// build and the pages both go through here.
import { findProblems } from './validate.ts';

type Times = { opens: string; closes: string } | null;

export type Stock = {
  state: 'in' | 'low' | 'out' | 'back';
  // Only when low
  count?: number;
  // Only when back
  backOn?: string;
  updatedAt: string;
};

export type Photo = { file: string; width: number; height: number; alt: string };

// Only the parts the pages read so far. The schema holds the whole shape
export type Site = {
  publishedAt: string;
  contact: {
    phone: string;
    mobile: string;
    address: { lines: string[]; town: string; postcode: string };
    deliveryMessage: string;
  };
  hours: Record<
    'monday' | 'tuesday' | 'wednesday' | 'thursday' | 'friday' | 'saturday' | 'sunday',
    Times
  >;
  banner: string | null;
  home: {
    message: string;
    steps: { title: string; text: string }[];
    popularItems: string[];
    photo: Photo | null;
  };
  menu: {
    number: string;
    type: 'baked' | 'steamed' | 'cake';
    nameEn: string;
    nameZh: string;
    pack: string;
    pricePer: 'item' | 'pack';
    pricePence?: number;
    variants?: { nameEn: string; nameZh: string; pricePence: number }[];
    // null means not entered, which is never the same as none
    allergens: string[] | null;
    stock: Stock;
    photo: Photo | null;
  }[];
  gallery: { designNo: number; photo: Photo; description: string; tags: string[] }[];
};

export function parseSite(text: string): Site {
  const problems = findProblems(text);
  if (problems.length) {
    throw new Error(`The site data is wrong:\n${problems.join('\n')}`);
  }
  return JSON.parse(text.replace(/^\uFEFF/, '')) as Site;
}
