// How times, money, stock and allergens are written on the site
import type { Site, Stock } from './site.ts';

/** "09:30" is written 9:30am */
export function clock(time: string): string {
  const [hour, minute] = time.split(':').map(Number) as [number, number];
  const past = minute ? `:${String(minute).padStart(2, '0')}` : '';
  return `${hour % 12 || 12}${past}${hour < 12 ? 'am' : 'pm'}`;
}

/** Money is held as whole pence, so no sum is ever done in fractions */
export const pounds = (pence: number): string =>
  `£${Math.floor(pence / 100)}.${String(pence % 100).padStart(2, '0')}`;

type Priced = {
  pack: string;
  pricePer: string;
  // An item has one price or a list of variants, never both
  pricePence?: number;
  variants?: readonly { pricePence: number }[];
};

/** How many are in a box, or nothing if the pack doesn't plainly say */
const inBox = (pack: string): number | undefined => {
  const count = /^Box of ([1-9]\d{0,2})$/.exec(pack)?.[1];
  return count ? Number(count) : undefined;
};

export function priceOf({ pack, pricePer, pricePence, variants }: Priced): string {
  const price = variants
    ? `From ${pounds(Math.min(...variants.map((variant) => variant.pricePence)))}`
    : pounds(pricePence as number);
  if (pricePer !== 'item' || pack === 'Each') return price;
  const count = inBox(pack);
  // With several prices there is no one total
  return count && pricePence
    ? `${price} each, ${pounds(pricePence * count)} a box`
    : `${price} each`;
}

const weekdays = [
  'Sunday',
  'Monday',
  'Tuesday',
  'Wednesday',
  'Thursday',
  'Friday',
  'Saturday',
];
const months = [
  'January',
  'February',
  'March',
  'April',
  'May',
  'June',
  'July',
  'August',
  'September',
  'October',
  'November',
  'December',
];

/** A date with no time, read as UTC so that no time zone can move it a day */
function day(date: string): string {
  const at = new Date(`${date}T00:00:00Z`);
  return `${weekdays[at.getUTCDay()]} ${at.getUTCDate()} ${months[at.getUTCMonth()]}`;
}

export function stockLabel({ state, count, backOn }: Omit<Stock, 'updatedAt'>): string {
  if (state === 'low') return `Only ${count} left`;
  if (state === 'out') return 'Sold out';
  // The schema makes sure a date comes with "back"
  if (state === 'back') return `Back on ${day(backOn as string)}`;
  return 'In stock';
}

const inLondon = new Intl.DateTimeFormat('en-GB', {
  timeZone: 'Europe/London',
  year: 'numeric',
  month: 'numeric',
  day: 'numeric',
  hour: '2-digit',
  minute: '2-digit',
  hourCycle: 'h23',
});

const partsInLondon = (moment: string): Record<string, string> =>
  Object.fromEntries(
    inLondon.formatToParts(new Date(moment)).map(({ type, value }) => [type, value]),
  );

/** A moment as the date and time in the UK: 1 Jul 2026, 12:30am */
export function updatedLabel(updatedAt: string): string {
  const part = partsInLondon(updatedAt);
  const month = months[Number(part.month) - 1]?.slice(0, 3);
  return `${Number(part.day)} ${month} ${part.year}, ${clock(`${part.hour}:${part.minute}`)}`;
}

/** The day in the UK when the data was published: 1 July 2026 */
export function publishedLabel(publishedAt: string): string {
  const part = partsInLondon(publishedAt);
  return `${Number(part.day)} ${months[Number(part.month) - 1]} ${part.year}`;
}

// Listed here, as a data file may give the days in any order
const week = [
  ['monday', 'Monday'],
  ['tuesday', 'Tuesday'],
  ['wednesday', 'Wednesday'],
  ['thursday', 'Thursday'],
  ['friday', 'Friday'],
  ['saturday', 'Saturday'],
  ['sunday', 'Sunday'],
] as const;

export const openingHours = (hours: Site['hours']): { day: string; open: string }[] =>
  week.map(([key, day]) => {
    const times = hours[key];
    return {
      day,
      open: times ? `${clock(times.opens)} to ${clock(times.closes)}` : 'Closed',
    };
  });

/** Rounded up, so a download is never larger than it says */
export function fileSize(bytes: number): string {
  const kilobytes = Math.ceil(bytes / 1000);
  return kilobytes < 1000 ? `${kilobytes} KB` : `${Math.ceil(kilobytes / 100) / 10} MB`;
}

/** An allergen list that hasn't been entered is "not known", never "none" */
export function allergenText(allergens: readonly string[] | null): string {
  if (!allergens) return 'not known';
  if (!allergens.length) return 'none of the 14';
  return allergens.map((name) => name.replace('-', ' ')).join(', ');
}
