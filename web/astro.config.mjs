import { readFileSync } from 'node:fs';
import { resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { defineConfig } from 'astro/config';
import { parseSite } from './src/data/site.ts';

// SITE_JSON names a published file. Without it, the sample menu is used.
const siteData = (
  process.env.SITE_JSON
    ? resolve(process.env.SITE_JSON)
    : fileURLToPath(new URL('../shared/sample-site.json', import.meta.url))
).replaceAll('\\', '/');

// Stops a build on bad data even if no page reads it
const checkSiteData = {
  name: 'check-site-data',
  hooks: {
    'astro:build:start': () => {
      parseSite(readFileSync(siteData, 'utf8'));
    },
  },
};

export default defineConfig({
  integrations: [checkSiteData],
  // The content policy in public/_headers blocks inline code, so keep it in files
  build: { inlineStylesheets: 'never' },
  vite: {
    build: { assetsInlineLimit: 0 },
    // What src/data/load.ts imports
    resolve: {
      alias: [{ find: /^site-data\?raw$/, replacement: `${siteData}?raw` }],
    },
  },
});
