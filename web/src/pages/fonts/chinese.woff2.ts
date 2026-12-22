// The Chinese font, cut down at each build to the characters on the menu. The
// whole file is nearly 2 MB.
import source from '@fontsource/lxgw-wenkai-tc/files/lxgw-wenkai-tc-chinese-traditional-400-normal.woff2?inline';
import type { APIRoute } from 'astro';
import subsetFont from 'subset-font';
import { site } from '../../data/load.ts';
import { chineseCharacters } from '../../data/menu.ts';

export const GET: APIRoute = async () => {
  const whole = Buffer.from(source.slice(source.indexOf(',') + 1), 'base64');
  const cut = await subsetFont(whole, chineseCharacters(site.menu), {
    targetFormat: 'woff2',
    // Keeps the licence's address in the file, beside the copyright notice
    preserveNameIds: [13, 14],
  });
  return new Response(new Uint8Array(cut), {
    headers: { 'Content-Type': 'font/woff2' },
  });
};
