// Which pages the speed checks measure, worked out from the built files, so that
// a new page is measured without being listed

const cake = /^\/gallery\/cake-\d+\/$/;
// The whole gallery's later pages, which are the same kind as its first
const laterPage = /^\/gallery\/\d+\/$/;
const group = /^\/gallery\/[^/]+\/(\d+\/)?$/;

/** "404.html" gives "/404", as Lighthouse refuses an address that answers 404 */
const address = (file: string) =>
  `/${file.replace(/index\.html$/, '').replace(/\.html$/, '')}`;

/**
 * Home comes first. Unless every page is asked for, there is one group page and
 * one cake page, those that weigh the most, and one page of the whole gallery
 */
export function pagesToMeasure(
  files: string[],
  weigh: (address: string) => number,
  every = false,
): string[] {
  const all = files
    .filter((file) => file.endsWith('.html'))
    .map(address)
    .sort();
  if (!all.includes('/')) throw new Error('no pages found in the build');
  if (every) return all;

  const heaviest = (pages: string[]) =>
    pages
      .map((page) => ({ page, bytes: weigh(page) }))
      .sort((a, b) => b.bytes - a.bytes)
      .slice(0, 1)
      .map(({ page }) => page);

  const cakes = all.filter((page) => cake.test(page));
  const groups = all.filter(
    (page) => group.test(page) && !cake.test(page) && !laterPage.test(page),
  );
  const rest = all.filter(
    (page) => !cakes.includes(page) && !groups.includes(page) && !laterPage.test(page),
  );
  return [...rest, ...heaviest(groups), ...heaviest(cakes)];
}

/** A page's picture bytes: the largest copy of each picture in its HTML */
export function pictureBytes(html: string, size: (address: string) => number): number {
  let total = 0;
  for (const [tag] of html.matchAll(/<img\b[^>]*>/g)) {
    const value = (name: string) => tag.match(new RegExp(`\\s${name}="([^"]*)"`))?.[1];
    const largest = value('srcset')
      ?.split(',')
      .map((copy) => copy.trim().split(' '))
      .sort(([, a = ''], [, b = '']) => parseInt(b) - parseInt(a))[0]?.[0];
    const picture = largest ?? value('src');
    if (!picture) continue;

    const bytes = size(picture);
    if (!Number.isFinite(bytes)) throw new Error(`${picture} is not in the build`);
    total += bytes;
  }
  return total;
}
