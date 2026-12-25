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
import { crc32, deflateSync } from 'node:zlib';
import sharp from 'sharp';
import { afterAll, beforeAll, describe, expect, test } from 'vitest';
import { makeCopy, photoProblems } from '../src/data/photo-files.ts';
import {
  bandPhoto,
  copySizes,
  copyWidths,
  nextCakes,
  stripPhotos,
} from '../src/data/pictures.ts';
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

  test('home shows the next three cakes, or those there are', () => {
    const cakes = [4, 2, 9, 1, 7].map((designNo) => ({
      designNo,
      photo: photo(`cake-${designNo}.webp`),
      description: 'A cake',
      tags: [],
    }));
    const next = (count: number) =>
      nextCakes({ ...site([], []), gallery: cakes.slice(0, count) }).map(
        (cake) => cake.designNo,
      );

    expect(next(5)).toEqual([2, 9, 1]);
    expect(next(3)).toEqual([2, 9]);
    expect(next(2)).toEqual([2]);
    expect(next(1)).toEqual([]);
    expect(next(0)).toEqual([]);
  });

  // Worked out by hand. The wall's frames are 4 wide to 5 tall, the cards' 4 to 3
  test('a copy is cut to its frame, and never enlarged to fill it', () => {
    const sizes = (
      kind: Parameters<typeof copySizes>[0],
      width: number,
      height: number,
    ) =>
      copySizes(kind, photo('a.webp', width, height)).map(
        (size) => `${size.width}x${size.height}`,
      );

    expect(sizes('wall', 1200, 1500)).toEqual(['540x675', '800x1000']);
    // 900 tall leaves 720 of the width
    expect(sizes('wall', 1200, 900)).toEqual(['540x675', '720x900']);
    expect(sizes('wall', 600, 1600)).toEqual(['540x675', '600x750']);
    // A tall photo can't make a card's copy heavier, and a usual one isn't cut
    expect(sizes('card', 1200, 1600)).toEqual(['360x270', '540x405']);
    expect(sizes('card', 1200, 900)).toEqual(['360x270', '540x405']);
    // A cake's own page shows all of the photo
    expect(sizes('cake', 400, 1600)).toEqual(['400x1600']);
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
  const part = (background: string, width: number) =>
    sharp({ create: { width, height: 300, channels: 3, background } })
      .png()
      .toBuffer();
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

  // Adds a part to a PNG, straight after its header, which is always 33 bytes
  const pngWith = async (kind: string, value: Buffer) => {
    const png = await blank().png().toBuffer();
    const body = Buffer.concat([Buffer.from(kind), value]);
    const length = Buffer.alloc(4);
    length.writeUInt32BE(value.length);
    const check = Buffer.alloc(4);
    check.writeUInt32BE(crc32(body));
    return Buffer.concat([png.subarray(0, 33), length, body, check, png.subarray(33)]);
  };
  // Adds a comment to a JPEG, just before the picture itself
  const jpegWith = async (note: string) => {
    const jpeg = await blank().jpeg().toBuffer();
    const at = jpeg.indexOf(Buffer.from([0xff, 0xda]));
    const mark = Buffer.from([0xff, 0xfe, 0, note.length + 2]);
    return Buffer.concat([
      jpeg.subarray(0, at),
      mark,
      Buffer.from(note),
      jpeg.subarray(at),
    ]);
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
    const note = 'Taken outside the shop';
    save('note.jpg', await jpegWith(note));
    save('note.png', await pngWith('tEXt', Buffer.from(`Comment\0${note}`)));
    save(
      'packed-note.png',
      await pngWith(
        'zTXt',
        Buffer.concat([Buffer.from('Comment\0\0'), deflateSync(Buffer.from(note))]),
      ),
    );
    save(
      'unicode-note.png',
      await pngWith('iTXt', Buffer.from(`Comment\0\0\0\0\0${note}`)),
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
    ['a JPEG with a written note', photo('note.jpg'), /note\.jpg: carries/],
    ['a PNG with one', photo('note.png'), /note\.png: carries/],
    ['a PNG with a compressed one', photo('packed-note.png'), /note\.png: carries/],
    ['a PNG with one in any language', photo('unicode-note.png'), /note\.png: carries/],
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

  test('a copy can be cut to a shape, from the middle', async () => {
    // Red, then green in the middle half, then blue
    const stripes = await sharp({
      create: { width: 400, height: 300, channels: 3, background: '#00f' },
    })
      .composite([
        { input: await part('#f00', 100), left: 0, top: 0 },
        { input: await part('#0f0', 200), left: 100, top: 0 },
      ])
      .png()
      .toBuffer();
    save('stripes.png', stripes);

    const copy = await makeCopy(folder, 'photos/stripes.png', 160, 300);

    expect(await sharp(copy).metadata()).toMatchObject({ width: 160, height: 300 });
    const { channels } = await sharp(copy).stats();
    const [red, green, blue] = channels.map((channel) => channel.mean);
    expect(green).toBeGreaterThan(230);
    expect(red).toBeLessThan(20);
    expect(blue).toBeLessThan(20);
  });

  // 0.22 bytes for each dot: 80 KB for one picture on the gallery wall, so that
  // twelve stay under PERF-7's 1 MB
  test('a copy that would be too heavy is squeezed until it is not', async () => {
    const noise = await sharp({
      create: {
        width: 1000,
        height: 1250,
        channels: 3,
        background: '#888',
        noise: { type: 'gaussian', mean: 128, sigma: 90 },
      },
    })
      .png()
      .toBuffer();
    save('noise.png', noise);
    save('plain.png', await blank(1000, 1250).png().toBuffer());

    const copy = await makeCopy(folder, 'photos/noise.png', 540, 675);
    expect(copy.length).toBeLessThanOrEqual(80_190);
    expect(copy.length).toBeGreaterThan(40_000);
    // An ordinary one is left as it was
    const plain = await sharp(join(folder, 'photos', 'plain.png'))
      .resize({ width: 540, height: 675 })
      .webp({ quality: 80 })
      .toBuffer();
    expect((await makeCopy(folder, 'photos/plain.png', 540, 675)).equals(plain)).toBe(
      true,
    );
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

  test('there is one for home, each menu item and each gallery cake', () => {
    const data = sample();

    expect(data.home.photo).not.toBeNull();
    expect(data.menu.filter((item) => !item.photo)).toEqual([]);
    expect(data.gallery).toHaveLength(27);
    expect(named()).toHaveLength(63);
  });

  test('no two gallery cakes look the same', async () => {
    // Shrunk to 8 x 10 dots of colour, so only a real difference counts
    const seen = await Promise.all(
      sample().gallery.map(async ({ designNo, photo: { file } }) => ({
        designNo,
        dots: await sharp(join(shared, file))
          .resize(8, 10)
          .removeAlpha()
          .raw()
          .toBuffer(),
      })),
    );
    for (const [i, one] of seen.entries()) {
      for (const other of seen.slice(i + 1)) {
        const apart =
          one.dots.reduce(
            (sum, dot, at) => sum + Math.abs(dot - (other.dots[at] ?? 0)),
            0,
          ) / one.dots.length;
        expect(apart, `cakes ${one.designNo} and ${other.designNo}`).toBeGreaterThan(8);
      }
    }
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
