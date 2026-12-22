import { readFileSync } from 'node:fs';
import { defineConfig } from 'astro/config';
import { findProblems } from './src/data/validate.ts';

// SITE_JSON names a published file. Without it, the sample menu is used.
const siteData =
  process.env.SITE_JSON || new URL('../shared/sample-site.json', import.meta.url);

const checkSiteData = {
  name: 'check-site-data',
  hooks: {
    'astro:build:start': () => {
      const problems = findProblems(readFileSync(siteData, 'utf8'));
      if (problems.length) {
        throw new Error(`The site data is wrong:\n${problems.join('\n')}`);
      }
    },
  },
};

export default defineConfig({
  integrations: [checkSiteData],
  // The content policy in public/_headers blocks inline code, so keep it in files
  build: { inlineStylesheets: 'never' },
  vite: { build: { assetsInlineLimit: 0 } },
});
