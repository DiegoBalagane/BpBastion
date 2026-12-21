import { defineConfig } from '@playwright/test';

/**
 * End-to-end tests run against the FULL docker compose stack (see docs/deployment.md), never against a dev server.
 * Everything is configured through the environment; nothing secret is stored here (the throwaway user's
 * credentials are generated per run inside the test).
 *
 *   E2E_BASE_URL     front door of the stack            (default http://localhost)
 *   E2E_MAILPIT_URL  Mailpit UI/API of the stack        (default http://127.0.0.1:8025)
 *   E2E_CHANNEL      e.g. "chrome" to use an installed Chrome instead of Playwright's Chromium
 */
export default defineConfig({
  testDir: 'e2e',
  testMatch: '**/*.spec.ts',
  // One scenario that mutates shared stack state: run serially, never retry silently.
  fullyParallel: false,
  workers: 1,
  retries: 0,
  timeout: 180_000,
  expect: { timeout: 15_000 },
  reporter: [['list'], ['html', { open: 'never', outputFolder: 'playwright-report' }]],
  outputDir: 'test-results',
  use: {
    baseURL: process.env['E2E_BASE_URL'] ?? 'http://localhost',
    ...(process.env['E2E_CHANNEL'] ? { channel: process.env['E2E_CHANNEL'] } : {}),
    locale: 'pl-PL',
    acceptDownloads: true,
    // Artifacts only when something fails (they may contain the throwaway user's synthetic data).
    trace: 'retain-on-failure',
    screenshot: 'only-on-failure',
    video: 'off',
  },
});
