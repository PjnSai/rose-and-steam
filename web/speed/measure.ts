// Reads Lighthouse's report and judges each page against the limits. Anything
// missing is a failure, never a pass
import { BLOCKING_MS, LAYOUT_SHIFT, MAIN_CONTENT_MS } from '../limits.ts';

export type Figures = { mainContentMs: number; layoutShift: number; blockingMs: number };

/** The parts of Lighthouse's report that are read */
export type Report = {
  finalDisplayedUrl?: string;
  runtimeError?: { code?: string; message?: string };
  audits: Record<string, { numericValue?: number; details?: unknown } | undefined>;
};

const seconds = (ms: number) => `${(ms / 1000).toFixed(2)} s`;

const checks = [
  {
    figure: 'mainContentMs',
    audit: 'largest-contentful-paint',
    name: 'main content',
    limit: MAIN_CONTENT_MS,
    criterion: 'PERF-1',
    show: seconds,
  },
  {
    figure: 'layoutShift',
    audit: 'cumulative-layout-shift',
    name: 'layout shift',
    limit: LAYOUT_SHIFT,
    criterion: 'PERF-5',
    show: (shift: number) => shift.toFixed(3),
  },
  {
    figure: 'blockingMs',
    audit: 'total-blocking-time',
    name: 'blocking time',
    limit: BLOCKING_MS,
    criterion: 'PERF-6',
    show: (ms: number) => `${Math.round(ms)} ms`,
  },
] as const;

export function readReport(report: Report | undefined, url: string): Figures {
  if (!report) throw new Error('Lighthouse gave no report');
  const { runtimeError, finalDisplayedUrl, audits } = report;
  if (runtimeError) {
    throw new Error(`${runtimeError.code}: ${runtimeError.message}`);
  }
  if (finalDisplayedUrl !== url) {
    throw new Error(`asked for ${url} but ended at ${finalDisplayedUrl}`);
  }

  // As the browser checks do, no page may ask for anything from anywhere else
  const requests = audits['network-requests']?.details as
    { items?: { url: string }[] } | undefined;
  if (!requests?.items?.length) throw new Error('the report has no network-requests');
  const own = new URL(url).origin;
  const outside = requests.items
    .map((item) => item.url)
    .filter((each) => !each.startsWith('data:') && new URL(each).origin !== own);
  if (outside.length) throw new Error(`asked outside this server: ${outside.join(', ')}`);

  const figures = { mainContentMs: 0, layoutShift: 0, blockingMs: 0 };
  for (const { figure, audit } of checks) {
    const value = audits[audit]?.numericValue;
    if (value === undefined || !Number.isFinite(value)) {
      throw new Error(`the report has no figure for ${audit}`);
    }
    figures[figure] = value;
  }
  return figures;
}

const inWords = (figures: Figures) =>
  checks.map(({ figure, name, show }) => `${name} ${show(figures[figure])}`).join(', ');

const over = (figures: Figures) =>
  checks
    .filter(({ figure, limit }) => figures[figure] > limit)
    .map(
      ({ figure, name, limit, criterion, show }) =>
        `${name} ${show(figures[figure])}, limit ${show(limit)} (${criterion})`,
    );

// The middle of three, for each figure by itself
function middle(results: Figures[]): Figures {
  const of = (figure: keyof Figures) =>
    results.map((result) => result[figure]).sort((a, b) => a - b)[1] as number;
  return {
    mainContentMs: of('mainContentMs'),
    layoutShift: of('layoutShift'),
    blockingMs: of('blockingMs'),
  };
}

/** Measures the pages one at a time, and returns what is wrong with them */
export async function measurePages(
  paths: string[],
  measure: (path: string) => Promise<Figures>,
  print: (line: string) => void,
): Promise<string[]> {
  const [first] = paths;
  if (first === undefined) return ['no pages to measure'];
  // A cold start is slower, so the first load is thrown away
  print(`${first}  warm-up, not counted: ${inWords(await measure(first))}`);

  const problems: string[] = [];
  for (const path of paths) {
    try {
      let result = await measure(path);
      print(`${path}  ${inWords(result)}`);

      if (over(result).length) {
        const results = [result];
        for (const again of ['second', 'third']) {
          result = await measure(path);
          results.push(result);
          print(`${path}  ${again} try: ${inWords(result)}`);
        }
        result = middle(results);
        print(`${path}  middle of three: ${inWords(result)}`);
      }

      const failures = over(result);
      if (failures.length) {
        print(`${path}  OVER THE LIMIT`);
        problems.push(`${path}: ${failures.join('; ')}`);
      }
    } catch (error) {
      const why = `${path}: not measured: ${(error as Error).message}`;
      print(why);
      problems.push(why);
    }
  }
  return problems;
}
