/// <reference types="vitest/config" />
import { getViteConfig } from 'astro/config';

export default getViteConfig({
  test: {
    include: ['tests/**/*.test.ts'],
    // Several files run real builds, which share a cache folder in node_modules.
    // Two at once can fail while renaming it
    fileParallelism: false,
  },
});
