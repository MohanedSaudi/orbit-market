import { defineConfig } from '@playwright/test';
import base from '../playwright.config';

const webServer = Array.isArray(base.webServer)
  ? base.webServer.map((s) => ({ ...s, cwd: '../..' }))
  : undefined;

export default defineConfig({
  ...base,
  testDir: '.',
  outputDir: '../../dist/test-results-r2',
  reporter: [
    ['list'],
    ['html', { open: 'never', outputFolder: '../../dist/e2e-report-r2' }],
  ],
  webServer,
});
