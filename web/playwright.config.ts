import { defineConfig, devices } from '@playwright/test';

// The tests start the real host in safe mode (see e2e/host.ts), each with its own ports and data folder. The app and the
// introduction server come from a local copy of the Worker, which serves the build in dist.
export const SIGNAL_PORT = 8799;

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
  webServer: {
    command: `npx wrangler dev --port ${SIGNAL_PORT} --ip 127.0.0.1 --log-level warn`,
    cwd: '../signal',
    url: `http://127.0.0.1:${SIGNAL_PORT}/ice`,
    reuseExistingServer: true,
    timeout: 90_000,
    env: { WRANGLER_SEND_METRICS: 'false' },
  },
});
