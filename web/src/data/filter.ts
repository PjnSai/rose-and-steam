// What the menu's filters show. Runs in the visitor's browser, so it imports
// nothing. An empty type means every type.
export type Filters = { type: string; excluded: readonly string[] };
export type Filtered = { type: string; allergens: readonly string[] | null };
export type Counts = { shown: number; total: number; unknown: number };

export function isShown(item: Filtered, { type, excluded }: Filters): boolean {
  if (type && item.type !== type) return false;
  if (!excluded.length) return true;
  // Not entered is "not known", so it can never pass as free from something
  const { allergens } = item;
  if (!allergens) return false;
  return !excluded.some((name) => allergens.includes(name));
}

// Reads a row's data-allergens: missing is not entered, empty is none
export function allergensFrom(written: string | undefined): string[] | null {
  return written === undefined ? null : written.split(' ').filter(Boolean);
}

const items = (count: number) => (count === 1 ? 'item' : 'items');

/** "unknown" counts the items hidden only because their allergens are not known */
export function filterSummary(
  { shown, total, unknown }: Counts,
  excluded: readonly string[],
): string {
  let text = `Showing ${shown} of ${total} items.`;
  if (shown === total) text = `Showing all ${total} ${items(total)}.`;
  if (shown === 0) text = 'No items match.';

  if (excluded.length) {
    const names = excluded.map((name) => name.replace('-', ' '));
    const last = names.pop();
    const list = names.length ? `${names.join(', ')} or ${last}` : last;
    text += ` Leaving out anything with ${list}.`;
  }
  if (unknown) {
    const why = unknown === 1 ? 'is hidden because its' : 'are hidden because their';
    text += ` ${unknown} ${items(unknown)} ${why} allergens are not known.`;
  }
  if (shown === 0 && excluded.length) text += ' Choose fewer allergens to see more.';
  return text;
}
