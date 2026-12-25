import { defineConfig, globalIgnores } from 'eslint/config';
import astro from 'eslint-plugin-astro';
import tseslint from 'typescript-eslint';

export default defineConfig(
  globalIgnores([
    'dist/',
    '.astro/',
    '.wrangler/',
    'blob-report/',
    'playwright-report/',
    'test-results/',
  ]),
  tseslint.configs.strict,
  astro.configs.recommended,
);
