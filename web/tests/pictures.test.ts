// Which photos are shown, what a stored photo may be, and the smaller copies
import { spawnSync } from 'node:child_process';
import {
  cpSync,
  mkdirSync,
  mkdtempSync,
  readdirSync,
  readFileSync,
  rmSync,
  statSync,
  writeFileSync,
} from 'node:fs';
import { tmpdir } from 'node:os';
import { join, resolve } from 'node:path';
import sharp from 'sharp';
import { afterAll, beforeAll, describe, expect, test } from 'vitest';
import { makeCopy, photoProblems } from '../src/data/photo-files.ts';
import { bandPhoto, copyWidths, stripPhotos } from '../src/data/pictures.ts';
import type { Photo, Site } from '../src/data/site.ts';

const web = resolve(import.meta.dirname, '..');
const shared = resolve(web, '../shared');
const sample = () =>
  JSON.parse(readFileSync(join(shared, 'sample-site.json'), 'utf8')) as Site;

const photo = (name: string, width = 400, height = 300): Photo => ({
  file: `photos/${name}`,
  width,
  height,
  alt: `A picture of ${name}`,
});

describe('which photos are shown', () => {
  // Only the parts the rules read
  const site = (popular: string[], without: string[]) =>
    ({
      home: { popularItems: popular },
      menu: ['1', '2', '3', '4', '9'].map((number) => ({
        number,
        photo: without.includes(number) ? null : photo(`item-${number}.webp`),
      })),
      gallery: [],
    }) as unknown as Site;
  const files = (photos: Photo[]) => photos.map((each) => each.file);

  test('the menu top has the first three popular items that have a photo', () => {
    expect(files(stripPhotos(site(['9', '1', '2', '3', '4'], ['1'])))).toEqual([
      'photos/item-9.webp',
      'photos/item-2.webp',
      'photos/item-3.webp',
    ]);
  });

  test('with fewer than three, it has those there are', () => {
    expect(files(stripPhotos(site(['4', '1', '2'], ['1'])))).toEqual([
      'photos/item-4.webp',
      'photos/item-2.webp',
    ]);
    expect(stripPhotos(site(['1'], ['1']))).toEqual([]);
    expect(stripPhotos(site([], []))).toEqual([]);
  });

  test("the custom cakes band has the first gallery cake's photo", () => {
    const cake = (name: string) => ({
      designNo: 1,
      photo: photo(name),
      description: 'A cake',
      tags: [],
    });
    const two = { ...site([], []), gallery: [cake('first.webp'), cake('second.webp')] };

    expect(bandPhoto(two)?.file).toBe('photos/first.webp');
    expect(bandPhoto(site([], []))).toBeNull();
  });

  test('a small photo is never enlarged', () => {
    expect(copyWidths('hero', 1600)).toEqual([640, 960, 1280, 1600]);
    expect(copyWidths('hero', 800)).toEqual([640, 800]);
    expect(copyWidths('thumb', 100)).toEqual([96, 100]);
    expect(copyWidths('card', 200)).toEqual([200]);
    expect(copyWidths('card', 1600)).toEqual([360, 540]);
  });
});

describe('stored photos', () => {
  let folder: string;

  const blank = (width = 400, height = 300) =>
    sharp({ create: { width, height, channels: 3, background: '#c88' } });
  const save = (name: string, bytes: Buffer) =>
    writeFileSync(join(folder, 'photos', name), bytes);
  // Only the photo in the menu, so one fault gives one message
  const problems = async (...photos: Photo[]) =>
    (
      await photoProblems(
        { home: { photo: null }, menu: photos.map((p) => ({ photo: p })), gallery: [] },
        folder,
      )
    ).join('\n');
  // Bytes after a JPEG's end are ignored by readers, so this sets the size exactly
  const jpegOf = async (bytes: number) => {
    const jpeg = await blank().jpeg().toBuffer();
    return Buffer.concat([jpeg, Buffer.alloc(bytes - jpeg.length)]);
  };

  beforeAll(async () => {
    folder = mkdtempSync(join(tmpdir(), 'photos-'));
    mkdirSync(join(folder, 'photos'));
    save('good.webp', await blank().webp().toBuffer());
    save('good.png', await blank().png().toBuffer());
    save('png-inside.webp', await blank().png().toBuffer());
    save('words.webp', Buffer.from('not a picture'));
    save(
      'camera.jpg',
      await blank()
        .withExif({ IFD0: { Make: 'A phone' } })
        .jpeg()
        .toBuffer(),
    );
    save('at-limit.jpg', await jpegOf(400_000));
    save('over-limit.jpg', await jpegOf(400_001));
    save('large.png', await blank(1600, 1200).png().toBuffer());
  });

  afterAll(() => rmSync(folder, { recursive: true, force: true }));

  test('good ones pass, up to the size limit', async () => {
    expect(
      await problems(photo('good.webp'), photo('good.png'), photo('at-limit.jpg')),
    ).toBe('');
  });

  test.each([
    ['one that is missing', photo('gone.webp'), /photos\/gone\.webp: is missing/],
    ['a file that is not a picture', photo('words.webp'), /words\.webp: is not a/],
    ['one of another kind', photo('png-inside.webp'), /png-inside\.webp: is not a WEBP/],
    [
      'one of another size than the data says',
      photo('good.webp', 800, 600),
      /good\.webp: is 400 x 300, but the data says 800 x 600/,
    ],
    ['one with camera details', photo('camera.jpg'), /camera\.jpg: carries/],
    ['one over 400 KB', photo('over-limit.jpg'), /over-limit\.jpg: .*400 KB/],
  ])('refuses %s', async (_, bad, message) => {
    expect(await problems(bad)).toMatch(message);
  });

  test('a copy is WebP at the width asked for, with nothing carried over', async () => {
    for (const name of ['large.png', 'camera.jpg']) {
      const copy = await sharp(await makeCopy(folder, `photos/${name}`, 200)).metadata();

      expect(copy, name).toMatchObject({ format: 'webp', width: 200, height: 150 });
      expect([copy.exif, copy.xmp, copy.iptc], name).toEqual([
        undefined,
        undefined,
        undefined,
      ]);
    }
  });

  test('a copy is never larger than the stored photo', async () => {
    const copy = await sharp(await makeCopy(folder, 'photos/good.webp', 900)).metadata();

    expect(copy).toMatchObject({ width: 400, height: 300 });
  });

  test('a missing photo stops the build', () => {
    const data = sample();
    data.home.photo = photo('gone.webp');
    const site = mkdtempSync(join(tmpdir(), 'no-photo-'));
    try {
      const file = join(site, 'site.json');
      writeFileSync(file, JSON.stringify(data));
      cpSync(join(shared, 'photos'), join(site, 'photos'), { recursive: true });
      const env: NodeJS.ProcessEnv = { ...process.env, SITE_JSON: file };
      delete env.NODE_ENV;
      delete env.VITEST;
      const build = spawnSync(
        process.execPath,
        ['node_modules/astro/bin/astro.mjs', 'build', '--outDir', join(site, 'dist')],
        { cwd: web, env, encoding: 'utf8' },
      );

      expect(build.status).not.toBe(0);
      expect(build.stdout + build.stderr).toMatch(/photos\/gone\.webp: is missing/);
    } finally {
      rmSync(site, { recursive: true, force: true });
    }
  }, 60_000);
});

describe('the sample photos', () => {
  const named = () => {
    const data = sample();
    return [data.home, ...data.menu, ...data.gallery].flatMap((each) =>
      each.photo ? [each.photo.file] : [],
    );
  };

  test('there is one for home, each menu item and one gallery cake', () => {
    const data = sample();

    expect(data.home.photo).not.toBeNull();
    expect(data.menu.filter((item) => !item.photo)).toEqual([]);
    expect(data.gallery).toHaveLength(1);
    expect(named()).toHaveLength(37);
  });

  test('every one passes the checks', async () => {
    expect(await photoProblems(sample(), shared)).toEqual([]);
  });

  test('no file is left over in the folder', () => {
    const stored = readdirSync(join(shared, 'photos'))
      .filter((name) => statSync(join(shared, 'photos', name)).isFile())
      .map((name) => `photos/${name}`);

    expect(stored.sort()).toEqual(named().sort());
  });
});
