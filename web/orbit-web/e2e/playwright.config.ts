import { defineConfig, devices } from '@playwright/test';

declare const process: {
  readonly env: Record<string, string | undefined>;
};

const useLocalServers = process.env['E2E_LOCAL_SERVERS'] === '1';

const localApps = [
  ['storefront', 4200],
  ['vendor-portal', 4201],
  ['admin-portal', 4202],
] as const;

export default defineConfig({
  testDir: './src',
  outputDir: '../dist/test-results',
  fullyParallel: false,
  forbidOnly: Boolean(process.env['CI']),
  retries: process.env['CI'] ? 1 : 0,
  workers: 1,
  reporter: [
    ['list'],
    ['html', { open: 'never', outputFolder: '../dist/e2e-report' }],
  ],
  use: {
    trace: 'on-first-retry',
    screenshot: 'only-on-failure',
    video: 'retain-on-failure',
  },
  projects: [
    {
      name: 'chromium',
      use: { ...devices['Desktop Chrome'] },
    },
  ],
  webServer: useLocalServers
    ? localApps.map(([app, port]) => ({
        command: `pnpm exec nx serve-static ${app} --port ${port} --host 127.0.0.1`,
        cwd: '..',
        url: `http://127.0.0.1:${port}`,
        reuseExistingServer: !process.env['CI'],
        timeout: 120_000,
      }))
    : undefined,
});
