import { defineConfig, devices } from '@playwright/test';

// The tests start the real host in safe mode (see e2e/host.ts), each with its own ports and data folder.
export default defineConfig({
  testDir: './e2e',
  timeout: 90_000,
  fullyParallel: false,
  workers: 1,
  reporter: [['list']],
  use: {
    trace: 'retain-on-failure',
    launchOptions: { args: ['--mute-audio'] },
  },
  projects: [{ name: 'phone', use: { ...devices['Pixel 7'], locale: 'en-US' } }],
});
