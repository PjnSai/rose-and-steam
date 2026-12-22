// The smaller copies of each photo, made at build. The stored files are never
// published.
import type { APIRoute, GetStaticPaths } from 'astro';
import { site } from '../../data/load.ts';
import { copiesFor, makeCopy } from '../../data/photo-files.ts';
import { copyWidths, picturesUsed } from '../../data/pictures.ts';

export const getStaticPaths = (async () => {
  const used = picturesUsed(site).map(({ photo, kind }) => ({
    photo,
    widths: copyWidths(kind, photo.width),
  }));
  const copies = await copiesFor(__SITE_FOLDER__, used);
  return copies.map(({ name, file, width }) => ({
    params: { copy: name },
    props: { file, width },
  }));
}) satisfies GetStaticPaths;

export const GET: APIRoute<{ file: string; width: number }> = async ({ props }) => {
  const bytes = await makeCopy(__SITE_FOLDER__, props.file, props.width);
  return new Response(new Uint8Array(bytes), {
    headers: { 'Content-Type': 'image/webp' },
  });
};
