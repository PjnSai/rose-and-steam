// The one way pages get the site data. astro.config.mjs says which file
// "site-data" is, so what is shown is always what was checked.
import text from 'site-data?raw';
import { parseSite } from './site.ts';

export const site = parseSite(text);
