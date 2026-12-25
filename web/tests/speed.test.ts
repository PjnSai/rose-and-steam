// The speed checks' own rules: which pages are measured, how a result is read and
// when it fails. Lighthouse itself isn't run here
import { describe, expect, test } from 'vitest';
import { measurePages, readReport, type Figures, type Report } from '../speed/measure.ts';
import { pagesToMeasure, pictureBytes } from '../speed/pages.ts';

// Built files, as the build lists them
const files = [
  'index.html',
  '404.html',
  'menu/index.html',
  'contact/index.html',
  'gallery/index.html',
  'gallery/2/index.html',
  'gallery/cake-1/index.html',
  'gallery/cake-2/index.html',
  'gallery/cake-10/index.html',
  'gallery/fruit/index.html',
  'gallery/fruit/2/index.html',
  'gallery/tiered/index.html',
  '_astro/menu.js',
  'photos/cake-1.webp',
  'rose-and-steam-menu.pdf',
];

const weights: Record<string, number> = {
  '/gallery/cake-1/': 50,
  '/gallery/cake-2/': 90,
  '/gallery/cake-10/': 70,
  '/gallery/fruit/': 400,
  '/gallery/fruit/2/': 900,
  '/gallery/tiered/': 500,
};
const weigh = (address: string) => {
  const bytes = weights[address];
  if (bytes === undefined) throw new Error(`${address} was weighed, but isn't needed`);
  return bytes;
};

describe('which pages are measured', () => {
  test('one of each kind: the heaviest group and cake, and every other page', () => {
    expect(pagesToMeasure(files, weigh).sort()).toEqual([
      '/',
      '/404',
      '/contact/',
      '/gallery/',
      '/gallery/cake-2/',
      '/gallery/fruit/2/',
      '/menu/',
    ]);
  });

  test('a new page is measured without being listed', () => {
    expect(pagesToMeasure([...files, 'design/index.html'], weigh)).toContain('/design/');
  });

  test('every page, when asked', () => {
    const all = pagesToMeasure(files, weigh, true);
    expect(all).toHaveLength(12);
    expect(all).toEqual(expect.arrayContaining(['/gallery/2/', '/gallery/cake-1/']));
  });

  test('home comes first, as it is the one loaded to warm up', () => {
    expect(pagesToMeasure([...files].reverse(), weigh)[0]).toBe('/');
  });

  test('a build with no pages, or without home, fails', () => {
    expect(() => pagesToMeasure([], weigh)).toThrow('no pages');
    expect(() => pagesToMeasure(['404.html', '_astro/menu.js'], weigh)).toThrow(
      'no pages',
    );
  });

  test('a page weighs as much as the largest copy of each of its pictures', () => {
    const sizes: Record<string, number> = { '/a-2.webp': 300, '/b-9.webp': 40, '/c': 5 };
    const html = `
      <img src="/a-2.webp" srcset="/a-1.webp 480w, /a-2.webp 1200w, /a-0.webp 90w">
      <p>words</p>
      <img alt="x" srcset="/b-9.webp 800w, /b-1.webp 540w" src="/b-1.webp">
      <img src="/c" alt="">`;
    expect(pictureBytes(html, (address) => sizes[address] ?? NaN)).toBe(345);
  });

  test('a picture that is not in the build fails', () => {
    expect(() => pictureBytes('<img src="/gone.webp">', () => NaN)).toThrow('/gone.webp');
  });
});

const url = 'http://127.0.0.1:8788/menu/';

function report(change: (made: Report) => void = () => {}): Report {
  const made: Report = {
    finalDisplayedUrl: url,
    audits: {
      'largest-contentful-paint': { numericValue: 1170 },
      'cumulative-layout-shift': { numericValue: 0 },
      'total-blocking-time': { numericValue: 25 },
      'network-requests': {
        details: { items: [{ url }, { url: 'data:image/png;base64,AA' }] },
      },
    },
  };
  change(made);
  return made;
}

describe("reading Lighthouse's report", () => {
  test('gives the three figures', () => {
    expect(readReport(report(), url)).toEqual({
      mainContentMs: 1170,
      layoutShift: 0,
      blockingMs: 25,
    });
  });

  test.each<[string, (made: Report) => void, string]>([
    [
      'an error from the load',
      (made) => (made.runtimeError = { code: 'NO_FCP', message: 'no paint' }),
      'NO_FCP',
    ],
    [
      'another page than the one asked for',
      (made) => (made.finalDisplayedUrl = 'http://127.0.0.1:8788/'),
      'ended at',
    ],
    [
      'no main content figure',
      (made) => delete made.audits['largest-contentful-paint'],
      'largest-contentful-paint',
    ],
    [
      'a layout shift with no number',
      (made) => (made.audits['cumulative-layout-shift'] = {}),
      'cumulative-layout-shift',
    ],
    [
      'blocking time that is not a number',
      (made) => (made.audits['total-blocking-time'] = { numericValue: NaN }),
      'total-blocking-time',
    ],
    [
      'no list of requests',
      (made) => delete made.audits['network-requests'],
      'network-requests',
    ],
    [
      'an empty list of requests',
      (made) => (made.audits['network-requests'] = { details: { items: [] } }),
      'network-requests',
    ],
    [
      'a request to another address',
      (made) =>
        (made.audits['network-requests'] = {
          details: { items: [{ url }, { url: 'http://elsewhere.invalid/x.js' }] },
        }),
      'elsewhere.invalid',
    ],
  ])('fails on %s', (_name, change, message) => {
    expect(() => readReport(report(change), url)).toThrow(message);
  });

  test('fails when there is no report at all', () => {
    expect(() => readReport(undefined, url)).toThrow('no report');
  });
});

const quick: Figures = { mainContentMs: 1000, layoutShift: 0, blockingMs: 0 };

// Hands out each page's results in turn, and records what was asked and printed
function lab(results: Record<string, (Partial<Figures> | Error)[]>) {
  const asked: string[] = [];
  const printed: string[] = [];
  const measure = async (path: string) => {
    asked.push(path);
    const next = results[path]?.shift() ?? {};
    if (next instanceof Error) throw next;
    return { ...quick, ...next };
  };
  const run = (paths: string[]) =>
    measurePages(paths, measure, (line) => printed.push(line));
  return { asked, printed, run };
}

describe('measuring and judging', () => {
  test('one load is not counted, then each page within its limits is measured once', async () => {
    // Over every limit while warming up, which must not matter
    const slow = { mainContentMs: 9000, layoutShift: 1, blockingMs: 900 };
    const { asked, printed, run } = lab({ '/': [slow] });

    expect(await run(['/', '/menu/'])).toEqual([]);
    expect(asked).toEqual(['/', '/', '/menu/']);
    expect(printed.join('\n')).toMatch(/not counted.*9\.00 s/);
  });

  test('figures exactly on the limits pass', async () => {
    const onLimit = { mainContentMs: 2500, layoutShift: 0.1, blockingMs: 200 };
    const { asked, run } = lab({ '/': [{}, onLimit] });

    expect(await run(['/'])).toEqual([]);
    expect(asked).toEqual(['/', '/']);
  });

  test.each<[string, keyof Figures, number, string]>([
    ['main content', 'mainContentMs', 2501, 'PERF-1'],
    ['layout shift', 'layoutShift', 0.101, 'PERF-5'],
    ['blocking time', 'blockingMs', 201, 'PERF-6'],
  ])('%s over its limit fails', async (_name, figure, value, criterion) => {
    const over = { [figure]: value };
    const { asked, run } = lab({ '/menu/': [over, over, over] });

    const problems = await run(['/', '/menu/']);

    expect(problems).toHaveLength(1);
    expect(problems[0]).toContain('/menu/');
    expect(problems[0]).toContain(criterion);
    expect(asked).toEqual(['/', '/', '/menu/', '/menu/', '/menu/']);
  });

  test('a page over once is measured twice more, and the middle result counts', async () => {
    const at = (mainContentMs: number) => ({ mainContentMs });
    const passes = lab({ '/': [{}, at(2900), at(1200), at(1300)] });
    expect(await passes.run(['/'])).toEqual([]);

    const fails = lab({ '/': [{}, at(2900), at(1200), at(2700)] });
    expect(await fails.run(['/'])).toHaveLength(1);

    // Every result is printed, with the first
    for (const figure of ['2.90 s', '1.20 s', '1.30 s']) {
      expect(passes.printed.join('\n')).toContain(figure);
    }
  });

  test('the middle result is taken for each figure by itself', async () => {
    const { asked, run } = lab({
      '/': [
        {},
        { blockingMs: 500 },
        { blockingMs: 10, layoutShift: 0.5 },
        { blockingMs: 20 },
      ],
    });

    expect(await run(['/'])).toEqual([]);
    expect(asked).toHaveLength(4);
  });

  test('a page that cannot be measured fails, and the rest are still measured', async () => {
    const { asked, printed, run } = lab({ '/menu/': [new Error('NO_FCP')] });

    const problems = await run(['/', '/menu/', '/contact/']);

    expect(problems).toHaveLength(1);
    expect(problems[0]).toMatch(/\/menu\/.*NO_FCP/);
    expect(asked).toContain('/contact/');
    expect(printed.join('\n')).toContain('NO_FCP');
  });

  test('a page that fails on a second try fails', async () => {
    const { run } = lab({ '/': [{}, { blockingMs: 900 }, new Error('gone')] });

    expect((await run(['/']))[0]).toContain('gone');
  });

  test('no pages is a failure', async () => {
    const { run } = lab({});

    expect(await run([])).toEqual(['no pages to measure']);
  });
});
