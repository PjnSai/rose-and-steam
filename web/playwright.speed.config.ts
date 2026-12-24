// The speed checks. They run on their own, never beside the browser checks, which
// would slow the pages being timed
import { defineConfig } from '@playwright/test';
import { SPEED_CHECK_MS, SPEED_EVERY_PAGE_MS } from './limits';
import browserChecks from './playwright.config';

export default defineConfig({
  testDir: 'speed',
  outputDir: 'test-results/speed',
  workers: 1,
  forbidOnly: true,
  retries: 0,
  reporter: 'list',
  // The same server, on the built site, and the same rule that blocks other addresses
  use: browserChecks.use,
  webServer: browserChecks.webServer,
  // The script in package.json picks one
  projects: [
    { name: 'each-kind', timeout: SPEED_CHECK_MS },
    { name: 'every-page', timeout: SPEED_EVERY_PAGE_MS },
  ],
});
