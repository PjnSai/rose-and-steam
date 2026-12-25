import { Ajv2020, type ErrorObject } from 'ajv/dist/2020.js';
import schema from '../../../shared/site.schema.json' with { type: 'json' };
import { contactProblems } from './contacts.ts';
import { slugOf, slugProblem } from './gallery.ts';

const matchesSchema = new Ajv2020({ allErrors: true, allowUnionTypes: true }).compile(
  schema,
);

// The parts the rules below read. The schema has already checked their shape.
type Checked = {
  publishedAt: string;
  hours: Record<string, { opens: string; closes: string } | null>;
  closedDays: { date: string }[];
  home: { popularItems: string[] };
  menu: { number: string; stock: { backOn?: string; updatedAt: string } }[];
  gallery: { designNo: number; tags: string[] }[];
};

// JSON.parse keeps only the last of two fields with the same name, so an earlier
// list of allergens or a weekday would vanish without a word
function repeatedFields(text: string): string[] {
  const tokens = text.match(/"(?:[^"\\]|\\.)*"|[{}[\]:]/g) ?? [];
  const open: Set<string>[] = [];
  const found: string[] = [];
  tokens.forEach((token, i) => {
    if (token === '{' || token === '[') open.push(new Set());
    else if (token === '}' || token === ']') open.pop();
    else if (tokens[i + 1] === ':') {
      const name = JSON.parse(token) as string;
      const names = open.at(-1);
      if (names?.has(name)) found.push(`"${name}" is written twice in the same place`);
      names?.add(name);
    }
  });
  return found;
}

function schemaProblem({ instancePath, keyword, params, message }: ErrorObject): string {
  const path = instancePath || '(top level)';
  if (keyword === 'false schema') return `${path}: is not allowed here`;
  if (keyword === 'additionalProperties') {
    return `${path}: has an unknown field "${params.additionalProperty}"`;
  }
  return `${path}: ${message}`;
}

// Nothing here compares with today: an old release must stay valid, so undo works
function ruleProblems(site: Checked): string[] {
  const found: string[] = [];

  const realDate = (path: string, value: string) => {
    const day = value.slice(0, 10);
    if (!new Date(`${day}T00:00:00Z`).toJSON()?.startsWith(day)) {
      found.push(`${path}: "${day}" is not a real date`);
    }
  };
  const noRepeats = (values: (string | number)[], path: (i: number) => string) => {
    values.forEach((value, i) => {
      if (values.indexOf(value) < i) found.push(`${path(i)}: ${value} is already used`);
    });
  };

  realDate('/publishedAt', site.publishedAt);
  site.closedDays.forEach(({ date }, i) => realDate(`/closedDays/${i}/date`, date));
  site.menu.forEach(({ stock }, i) => {
    realDate(`/menu/${i}/stock/updatedAt`, stock.updatedAt);
    if (stock.backOn) realDate(`/menu/${i}/stock/backOn`, stock.backOn);
  });

  for (const [day, times] of Object.entries(site.hours)) {
    if (times && times.closes <= times.opens) {
      found.push(`/hours/${day}: closing time must be after opening time`);
    }
  }

  const numbers = site.menu.map((item) => item.number);
  noRepeats(numbers, (i) => `/menu/${i}/number`);
  noRepeats(
    site.gallery.map((design) => design.designNo),
    (i) => `/gallery/${i}/designNo`,
  );
  // Each tag is a group with its own address
  const tagAt = new Map<string, string>();
  site.gallery.forEach(({ tags }, i) => {
    tags.forEach((tag, j) => {
      const slug = slugOf(tag);
      const first = tagAt.get(slug) ?? tag;
      tagAt.set(slug, first);
      const shared =
        first === tag ? undefined : `would share /gallery/${slug}/ with "${first}"`;
      const wrong = slugProblem(slug) ?? shared;
      if (wrong) found.push(`/gallery/${i}/tags/${j}: "${tag}" ${wrong}`);
    });
  });
  noRepeats(
    site.closedDays.map((day) => day.date),
    (i) => `/closedDays/${i}/date`,
  );
  site.home.popularItems.forEach((number, i) => {
    if (!numbers.includes(number)) {
      found.push(`/home/popularItems/${i}: there is no menu item ${number}`);
    }
  });

  return found;
}

/** Every problem found in the text of a site.json. An empty list means it's good. */
export function findProblems(text: string): string[] {
  // Windows tools often start a UTF-8 file with a mark that JSON.parse refuses
  const json = text.replace(/^\uFEFF/, '');
  let data: unknown;
  try {
    data = JSON.parse(json);
  } catch (error) {
    return [`not valid JSON: ${(error as Error).message}`];
  }

  const repeated = repeatedFields(json);
  if (repeated.length) return repeated;

  if (!matchesSchema(data)) {
    // "if" errors only repeat the error underneath them
    return (matchesSchema.errors ?? [])
      .filter((error) => error.keyword !== 'if')
      .map(schemaProblem);
  }

  return [...ruleProblems(data as unknown as Checked), ...contactProblems(data)];
}
