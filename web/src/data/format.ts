// How times and money are written on the site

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

export function priceOf({ pack, pricePer, pricePence, variants }: Priced): string {
  const price = variants
    ? `From ${pounds(Math.min(...variants.map((variant) => variant.pricePence)))}`
    : pounds(pricePence as number);
  return pricePer === 'item' && pack !== 'Each' ? `${price} each` : price;
}
