import { defineConfig, devices } from '@playwright/test';

export default defineConfig({
  testDir: './scenarios',
  outputDir: './runtime/results',
  timeout: 90_000,
  fullyParallel: false,
  workers: 1,
  retries: 0,
  reporter: [['list', { printSteps: true }], ['html', { outputFolder: './runtime/report', open: 'never' }]],
  use: {
    baseURL: process.env.PLAYWRIGHT_BASE_URL ?? 'https://localhost:18443',
    ignoreHTTPSErrors: true,
    trace: 'retain-on-failure',
    ...devices['Desktop Chrome'],
  },
});
