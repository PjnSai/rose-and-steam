import { defineConfig, devices } from '@playwright/test';

const port = 8788;

export default defineConfig({
  testDir: 'e2e',
  // Many tests visit every page, and the gallery has over 30. Tests in one file run
  // side by side, and the longest gets two minutes
  fullyParallel: true,
  timeout: 2 * 60_000,
  forbidOnly: true,
  retries: 0,
  globalTimeout: 5 * 60_000,
  reporter: 'list',
  use: {
    baseURL: `http://127.0.0.1:${port}`,
    // So that something missing still fails quickly
    actionTimeout: 10_000,
    navigationTimeout: 30_000,
    // The browser can't look up any outside name, even for its own purposes
    launchOptions: {
      args: ['--host-resolver-rules=MAP * ~NOTFOUND, EXCLUDE 127.0.0.1'],
    },
  },
  projects: [{ name: 'chromium', use: devices['Desktop Chrome'] }],
  webServer: {
    command: `node e2e/serve.mjs ${port}`,
    port,
    // A server that is already running may hold an old build
    reuseExistingServer: false,
    timeout: 120_000,
  },
});
