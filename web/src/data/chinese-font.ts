// The Chinese font, cut down to the characters on the menu. The whole file is nearly
// 2 MB.
import source from '@fontsource/lxgw-wenkai-tc/files/lxgw-wenkai-tc-chinese-traditional-400-normal.woff2?inline';
import subsetFont from 'subset-font';
import { chineseCharacters } from './menu.ts';
import type { Site } from './site.ts';

export async function chineseFont(menu: Site['menu']): Promise<Buffer> {
  const whole = Buffer.from(source.slice(source.indexOf(',') + 1), 'base64');
  return subsetFont(whole, chineseCharacters(menu), {
    targetFormat: 'woff2',
    // Keeps the licence's address in the file, beside the copyright notice
    preserveNameIds: [13, 14],
  });
}
