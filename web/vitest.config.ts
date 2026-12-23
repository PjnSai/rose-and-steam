/// <reference types="vitest/config" />
import { getViteConfig } from 'astro/config';

export default getViteConfig({
  test: {
    include: ['tests/**/*.test.ts'],
    // Several files run real builds, which share a cache folder in node_modules.
    // Two at once can fail while renaming it
    fileParallelism: false,
    // Vitest empties style files unless told not to, and the PDF is printed with this
    css: { include: /menu-sheet\.css/ },
  },
});
