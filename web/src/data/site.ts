// Reads the text of a site.json and refuses it unless every check passes. The
// build and the pages both go through here.
import { findProblems } from './validate.ts';

type Times = { opens: string; closes: string } | null;

// Only the parts the pages read so far. The schema holds the whole shape
export type Site = {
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
  };
  menu: {
    number: string;
    nameEn: string;
    nameZh: string;
    pack: string;
    pricePer: 'item' | 'pack';
    pricePence?: number;
    variants?: { pricePence: number }[];
  }[];
};

export function parseSite(text: string): Site {
  const problems = findProblems(text);
  if (problems.length) {
    throw new Error(`The site data is wrong:\n${problems.join('\n')}`);
  }
  return JSON.parse(text.replace(/^\uFEFF/, '')) as Site;
}
