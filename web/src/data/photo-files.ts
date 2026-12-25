// The photo files that sit beside site.json: checked at build, then copied
import { createHash } from 'node:crypto';
import { readFile } from 'node:fs/promises';
import { basename, extname, join } from 'node:path';
import sharp from 'sharp';
import { COPY_BYTES_PER_DOT, SMALL_COPY_DOTS, STORED_PHOTO_BYTES } from '../../limits.ts';
import type { Size } from './pictures.ts';
import type { Photo } from './site.ts';

const quality = 80;
const formats: Record<string, string> = {
  '.jpg': 'jpeg',
  '.png': 'png',
  '.webp': 'webp',
};

type Named = { photo: Photo | null };
// Only the parts that name photos
type Photos = { home: Named; menu: Named[]; gallery: Named[] };

/** Whether a JPEG has a comment, which sharp doesn't report. A JPEG is a list of parts,
 * each with its kind and length, up to the picture itself */
function hasJpegComment(bytes: Buffer): boolean {
  let at = 2;
  while (at + 4 <= bytes.length && bytes[at] === 0xff) {
    const kind = bytes[at + 1];
    if (kind === 0xfe) return true;
    if (kind === 0xda) return false;
    // A part may be padded with extra 0xff before its kind
    at += kind === 0xff ? 1 : 2 + bytes.readUInt16BE(at + 2);
  }
  return false;
}

async function problem(folder: string, photo: Photo): Promise<string | undefined> {
  let bytes: Buffer;
  try {
    bytes = await readFile(join(folder, photo.file));
  } catch {
    return 'is missing';
  }
  if (bytes.length > STORED_PHOTO_BYTES) {
    return `is over the ${STORED_PHOTO_BYTES / 1000} KB limit`;
  }
  const about = await sharp(bytes)
    .metadata()
    .catch(() => null);
  if (!about) return 'is not a picture that can be read';
  const expected = formats[extname(photo.file)] ?? '';
  if (about.format !== expected) return `is not a ${expected.toUpperCase()} picture`;
  if (about.width !== photo.width || about.height !== photo.height) {
    return `is ${about.width} x ${about.height}, but the data says ${photo.width} x ${photo.height}`;
  }
  // The stored files are public in the repository, so nothing about where or how
  // one was taken may stay in it
  const note = about.comments?.length || (expected === 'jpeg' && hasJpegComment(bytes));
  if (about.exif || about.xmp || about.iptc || note) {
    return 'carries camera or location details, or a written note. Remove them first';
  }
}

/** What is wrong with the photos the data names. An empty list means they're good */
export async function photoProblems(site: Photos, folder: string): Promise<string[]> {
  const found: string[] = [];
  for (const { photo } of [site.home, ...site.menu, ...site.gallery]) {
    if (!photo) continue;
    const wrong = await problem(folder, photo);
    if (wrong) found.push(`${photo.file}: ${wrong}`);
  }
  return found;
}

/** The name of a smaller copy. It changes when the stored photo does */
export async function copyName(folder: string, file: string, size: Size) {
  const hash = createHash('sha256')
    .update(await readFile(join(folder, file)))
    .update(`${quality} ${size.height}`)
    .digest('hex')
    .slice(0, 8);
  return `${basename(file, extname(file))}-${size.width}w-${hash}`;
}

/** A WebP copy, no larger than the stored photo and with none of its details. With
 * a height, what doesn't fit that shape is cut off evenly, as object-fit does */
export async function makeCopy(
  folder: string,
  file: string,
  width: number,
  height?: number,
): Promise<Buffer> {
  const picture = sharp(await readFile(join(folder, file))).resize({
    width,
    height,
    withoutEnlargement: true,
  });
  // Few photos need a second try: only very busy ones are too heavy
  for (let at = quality; ; at -= 10) {
    const { data, info } = await picture
      .clone()
      .webp({ quality: at })
      .toBuffer({ resolveWithObject: true });
    const dots = info.width * info.height;
    const most = dots < SMALL_COPY_DOTS ? Infinity : dots * COPY_BYTES_PER_DOT;
    if (data.length <= most || at <= 10) return data;
  }
}

/** Where a photo's copies are, for an <img> */
export async function sources(folder: string, photo: Photo, sizes: Size[]) {
  return Promise.all(
    sizes.map(async (size) => ({
      ...size,
      address: `/photos/${await copyName(folder, photo.file, size)}.webp`,
    })),
  );
}

/** One of each copy the pages ask for */
export async function copiesFor(folder: string, used: { photo: Photo; sizes: Size[] }[]) {
  const copies = new Map<string, { file: string; size: Size }>();
  for (const { photo, sizes } of used) {
    for (const size of sizes) {
      copies.set(await copyName(folder, photo.file, size), { file: photo.file, size });
    }
  }
  return [...copies].map(([name, copy]) => ({ name, ...copy }));
}
