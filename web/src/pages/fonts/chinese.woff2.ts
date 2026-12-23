import type { APIRoute } from 'astro';
import { chineseFont } from '../../data/chinese-font.ts';
import { site } from '../../data/load.ts';

export const GET: APIRoute = async () =>
  new Response(new Uint8Array(await chineseFont(site.menu)), {
    headers: { 'Content-Type': 'font/woff2' },
  });
