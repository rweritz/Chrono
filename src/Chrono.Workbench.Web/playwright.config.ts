import { defineConfig } from '@playwright/test';

const baseURL = 'http://127.0.0.1:4201';
export default defineConfig({
  testDir: './e2e',
  workers: 1,
  use: {
    baseURL,
    launchOptions: { executablePath: process.env.CHROMIUM_PATH }
  },
  webServer: {
    command: 'npm start -- --host 127.0.0.1 --port 4201',
    url: baseURL,
    reuseExistingServer: !process.env.CI
  }
});
