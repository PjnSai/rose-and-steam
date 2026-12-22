// The photo files that sit beside site.json: checked at build, then copied
import { createHash } from 'node:crypto';
import { readFile } from 'node:fs/promises';
import { basename, extname, join } from 'node:path';
import sharp from 'sharp';
import { STORED_PHOTO_BYTES } from '../../limits.ts';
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
  if (about.exif || about.xmp || about.iptc) {
    return 'carries camera or location details. Remove them first';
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
export async function copyName(folder: string, file: string, width: number) {
  const hash = createHash('sha256')
    .update(await readFile(join(folder, file)))
    .update(String(quality))
    .digest('hex')
    .slice(0, 8);
  return `${basename(file, extname(file))}-${width}w-${hash}`;
}

/** A WebP copy, no wider than the stored photo and with none of its details */
export async function makeCopy(folder: string, file: string, width: number) {
  return sharp(await readFile(join(folder, file)))
    .resize({ width, withoutEnlargement: true })
    .webp({ quality })
    .toBuffer();
}

/** Where a photo's copies are, for an <img> */
export async function sources(folder: string, photo: Photo, widths: number[]) {
  return Promise.all(
    widths.map(async (width) => ({
      width,
      address: `/photos/${await copyName(folder, photo.file, width)}.webp`,
    })),
  );
}

/** One of each copy the pages ask for */
export async function copiesFor(
  folder: string,
  used: { photo: Photo; widths: number[] }[],
) {
  const copies = new Map<string, { file: string; width: number }>();
  for (const { photo, widths } of used) {
    for (const width of widths) {
      const name = await copyName(folder, photo.file, width);
      copies.set(name, { file: photo.file, width });
    }
  }
  return [...copies].map(([name, copy]) => ({ name, ...copy }));
}
