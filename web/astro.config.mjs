import { readFileSync, rmSync } from 'node:fs';
import { dirname, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { defineConfig } from 'astro/config';
import { MENU_PDF } from './src/data/menu.ts';
import { photoProblems } from './src/data/photo-files.ts';
import { parseSite } from './src/data/site.ts';

// SITE_JSON names a published file. Without it, the sample menu is used.
const siteData = (
  process.env.SITE_JSON
    ? resolve(process.env.SITE_JSON)
    : fileURLToPath(new URL('../shared/sample-site.json', import.meta.url))
).replaceAll('\\', '/');
// Photos sit beside the data file
const siteFolder = dirname(siteData);

let outDir;

// Stops a build on bad data or a bad photo, even if no page reads it
const checkSiteData = {
  name: 'check-site-data',
  hooks: {
    'astro:config:done': ({ config }) => {
      outDir = config.outDir;
    },
    'astro:build:start': async () => {
      // Astro empties the folder only once these checks pass, and an old menu must
      // not outlive a build that fails
      rmSync(new URL(MENU_PDF, outDir), { force: true });

      const site = parseSite(readFileSync(siteData, 'utf8'));
      const problems = await photoProblems(site, siteFolder);
      if (problems.length) {
        throw new Error(`A photo is wrong:\n${problems.join('\n')}`);
      }
    },
  },
};

export default defineConfig({
  integrations: [checkSiteData],
  // The content policy in public/_headers blocks inline code, so keep it in files
  build: {
    inlineStylesheets: 'never',
    // Most of a build is making smaller copies of photos, which other threads do
    concurrency: 4,
  },
  vite: {
    build: { assetsInlineLimit: 0 },
    define: { __SITE_FOLDER__: JSON.stringify(siteFolder) },
    // What src/data/load.ts imports
    resolve: {
      alias: [{ find: /^site-data\?raw$/, replacement: `${siteData}?raw` }],
    },
  },
});
