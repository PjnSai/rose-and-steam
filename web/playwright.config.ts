import { defineConfig, devices } from '@playwright/test';

const port = 8788;

export default defineConfig({
  testDir: 'e2e',
  forbidOnly: true,
  retries: 0,
  globalTimeout: 5 * 60_000,
  reporter: 'list',
  use: {
    baseURL: `http://127.0.0.1:${port}`,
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
