// The smaller copies of each photo, made at build. The stored files are never
// published.
import type { APIRoute, GetStaticPaths } from 'astro';
import { site } from '../../data/load.ts';
import { copiesFor, makeCopy } from '../../data/photo-files.ts';
import { copySizes, picturesUsed, type Size } from '../../data/pictures.ts';

export const getStaticPaths = (async () => {
  const used = picturesUsed(site).map(({ photo, kind }) => ({
    photo,
    sizes: copySizes(kind, photo),
  }));
  const copies = await copiesFor(__SITE_FOLDER__, used);
  return copies.map(({ name, file, size }) => ({
    params: { copy: name },
    props: { file, size },
  }));
}) satisfies GetStaticPaths;

export const GET: APIRoute<{ file: string; size: Size }> = async ({ props }) => {
  const { file, size } = props;
  const bytes = await makeCopy(__SITE_FOLDER__, file, size.width, size.height);
  return new Response(new Uint8Array(bytes), {
    headers: { 'Content-Type': 'image/webp' },
  });
};
