import { devices, type Page } from '@playwright/test';
import { expect, test, type TestHost } from './host';

const openPanel = async (page: Page, host: TestHost, where = '') => {
  await page.goto(`${host.adminUrl}/#${host.adminToken}${where ? `&${where}` : ''}`);
  await expect(page.getByTestId('nav-overview')).toBeVisible();
};

/** In safe mode there is no Tailscale. The panel is told that this PC is ready and a phone is in the tailnet. */
const readyForPhones = (page: Page) =>
  page.route('**/api/status', async (route) => {
    const status = (await (await route.fetch()).json()) as { tailscale: object };
    await route.fulfill({
      json: {
        ...status,
        tailscale: { ...status.tailscale, signedIn: true, dnsName: 'laptop.tail1234.ts.net', route: 443, phones: [{ name: 'pixel', online: true }] },
      },
    });
  });

test.use({ viewport: { width: 1280, height: 860 }, isMobile: false, hasTouch: false });

test('without the token the panel shows nothing', async ({ page, host }) => {
  await page.goto(host.adminUrl);
  await expect(page.getByTestId('problem')).toHaveText('Open this page from the Earshot icon next to the clock.');
});

test('the token does not stay in the address', async ({ page, host }) => {
  await openPanel(page, host);
  expect(page.url()).toBe(`${host.adminUrl}/`);
});

test('shows the state and pauses the stream', async ({ page, host }) => {
  await openPanel(page, host);
  await expect(page.getByRole('heading', { name: 'Night Train Home' })).toBeVisible();
  await expect(page.getByTestId('listeners')).toHaveText('Nobody is listening');
  await page.getByRole('button', { name: 'Pause streaming' }).click();
  await page.getByRole('button', { name: 'Resume streaming' }).click();
  await expect(page.getByRole('button', { name: 'Pause streaming' })).toBeVisible();
});

test('what is missing is always one button away', async ({ page, host }) => {
  await openPanel(page, host);
  await expect(page.getByTestId('todo')).toHaveAttribute('data-page', 'setup');
  await page.getByTestId('todo').getByRole('button', { name: 'Next' }).click();
  await expect(page.getByTestId('install-all')).toHaveText('Next');
});

test('without remote access there is no QR to scan', async ({ page, host }) => {
  await openPanel(page, host, 'phone');
  await expect(page.getByTestId('phone-step')).toHaveAttribute('data-step', 'pc');
  await expect(page.getByTestId('qr')).toHaveCount(0);
  await expect(page.getByTestId('new-code')).toHaveCount(0);
});

test('a phone pairs with the QR, and only once', async ({ page, host, browser }) => {
  await readyForPhones(page);
  await openPanel(page, host, 'phone');
  const url = (await page.getByTestId('qr').getAttribute('data-url'))!;

  const phone = await browser.newContext({ ...devices['Pixel 7'], locale: 'en-US' });
  const app = await phone.newPage();
  await app.goto(url);
  await expect(app.getByTestId('title')).toHaveText('Night Train Home');
  expect(app.url()).toBe(`${host.url}/`);

  const other = await browser.newContext({ ...devices['Pixel 7'], locale: 'en-US' });
  const stranger = await other.newPage();
  await stranger.goto(url);
  await expect(stranger.getByTestId('pair-code')).toBeVisible();

  // It appears in the overview, and removing it sends the phone back to the pairing screen.
  await page.getByTestId('nav-overview').click();
  await expect(page.getByTestId('device')).toHaveCount(1);
  await page.getByRole('button', { name: 'Remove' }).click();
  await expect(page.getByTestId('device')).toHaveCount(0);
  await expect(app.getByTestId('pair-code')).toBeVisible();
  await phone.close();
  await other.close();
});

test('a phone pairs with the code', async ({ page, host, browser }) => {
  await readyForPhones(page);
  await openPanel(page, host, 'phone');
  await page.getByText('Without a camera').click();
  await page.getByTestId('new-code').click();
  const code = (await page.getByTestId('code').textContent())!;

  // The app speaks English even on a phone set to another language.
  const phone = await browser.newContext({ ...devices['Pixel 7'], locale: 'es-ES' });
  const app = await phone.newPage();
  await app.goto(host.url);
  await expect(app.getByRole('heading', { name: 'Connect to your PC' })).toBeVisible();
  await app.getByTestId('pair-code').fill(code === '000000' ? '000001' : '000000');
  await app.getByTestId('pair-submit').click();
  await expect(app.getByRole('alert')).toHaveText('That code is not valid or has expired. Create a new one on the PC.');
  await app.getByTestId('pair-code').fill(code);
  await app.getByTestId('pair-submit').click();
  await expect(app.getByTestId('title')).toBeVisible();
  await phone.close();
});

test('saves the settings', async ({ page, host }) => {
  await openPanel(page, host, 'settings');
  await page.getByTestId('config-switchOutput').uncheck();
  await page.getByTestId('config-graceSeconds').fill('40');
  await page.getByTestId('config-startWithWindows').check();
  await page.getByTestId('save').click();
  await expect(page.getByTestId('saved')).toBeVisible();
  await page.getByTestId('back').click();
  await expect(page.getByTestId('listeners')).toBeVisible();
  await page.getByTestId('open-settings').click();
  const config = await host.admin<{ switchOutput: boolean; graceSeconds: number; startWithWindows: boolean }>('GET', '/config');
  expect(config).toMatchObject({ switchOutput: false, graceSeconds: 40, startWithWindows: true });

  page.once('dialog', (dialog) => void dialog.accept());
  await page.getByTestId('undo').click();
  await expect(page.getByTestId('undone')).toBeVisible();
  await expect.poll(async () => (await host.admin<{ startWithWindows: boolean }>('GET', '/config')).startWithWindows).toBe(false);
});

test('the assistant lists what is missing and says what it would do', async ({ page, host }) => {
  await openPanel(page, host, 'setup');
  await expect(page.getByTestId('install-all')).toBeVisible();
  await expect(page.getByTestId('step-tailscale')).toHaveAttribute('data-state', 'missing');
  await page.getByTestId('show-plan').click();
  await expect(page.getByTestId('step-tailscale')).toContainText('Install Tailscale.Tailscale with winget');
  await expect(page.getByTestId('step-program')).toHaveAttribute('data-state', 'missing');

  // In safe mode it runs against fakes: the steps that need real programs fail, and the rest is done.
  await page.getByTestId('install-all').click();
  await expect(page.getByTestId('step-program')).toHaveAttribute('data-state', 'done');
  await expect(page.getByTestId('step-startup')).toHaveAttribute('data-state', 'done');
  await expect(page.getByTestId('step-cable')).toHaveAttribute('data-state', 'done');
  await expect(page.getByTestId('step-tailscale')).toHaveAttribute('data-state', 'failed');
  await expect(page.getByTestId('install-all')).toBeEnabled();
  await expect(page.getByTestId('setup-ask')).toContainText('Press Next to try again');
});


test('when the PC is off, the phone says so and recovers', async ({ browser, host }) => {
  const phone = await browser.newContext({ ...devices['Pixel 7'], locale: 'en-US', serviceWorkers: 'allow' });
  const app = await phone.newPage();
  await host.open(app);
  // The service worker keeps the app available without connection.
  await app.evaluate(async () => void (await navigator.serviceWorker.ready));
  await app.waitForTimeout(500);
  await phone.setOffline(true);
  await app.reload();
  await expect(app.getByRole('heading', { name: 'Can’t reach your PC' })).toBeVisible();

  // The help about Tailscale is part of the app, so it opens without the PC, pictures included.
  await app.getByTestId('how-to-fix').click();
  const help = app.getByTestId('tailscale-help');
  await expect(help.getByRole('heading', { name: 'Is Tailscale on?' })).toBeVisible();
  await expect(help.getByRole('img')).toHaveCount(2);
  for (const image of await help.getByRole('img').all()) {
    await expect.poll(() => image.evaluate((img: HTMLImageElement) => img.naturalWidth)).toBeGreaterThan(0);
  }
  await help.getByRole('button', { name: 'Close' }).click();
  await expect(help).toBeHidden();

  await phone.setOffline(false);
  await app.getByTestId('retry').click();
  await expect(app.getByTestId('title')).toBeVisible();
  await phone.close();
});

test('when the PC stops answering, the player asks whether Tailscale is on', async ({ browser, host }) => {
  const phone = await browser.newContext({ ...devices['Pixel 7'], locale: 'en-US' });
  const app = await phone.newPage();
  await host.open(app);
  await expect(app.getByTestId('title')).toBeVisible();
  await phone.setOffline(true);
  const warning = app.getByTestId('unreachable');
  await expect(warning).toHaveText(/Is Tailscale on\?/, { timeout: 30_000 });
  await warning.click();
  await expect(app.getByTestId('tailscale-help')).toBeVisible();
  await app.keyboard.press('Escape');
  await phone.setOffline(false);
  await expect(warning).toBeHidden({ timeout: 30_000 });
  await phone.close();
});

test('a copy that is not the installed one says it does not update itself', async ({ page, host }) => {
  await openPanel(page, host);
  await page.getByTestId('open-settings').click();
  await expect(page.getByTestId('update-status')).toHaveText(/^Version \d+\.\d+\.\d+\. This copy does not update itself/);
  await expect(page.getByTestId('check-updates')).toBeHidden();
});

test('where Spicetify is installed, the panel offers the extension and installs it with one button', async ({ page, host }) => {
  // Safe mode never looks for Spicetify, so the panel is told it is there.
  let installs = 0;
  let state = 'idle';
  await page.route('**/api/status', async (route) => {
    const status = (await (await route.fetch()).json()) as object;
    await route.fulfill({ json: { ...status, extension: { available: true, installed: false, connected: false, state, error: null } } });
  });
  await page.route('**/api/extension/install', async (route) => {
    installs++;
    state = 'installing';
    await route.fulfill({ status: 202 });
  });
  await openPanel(page, host);
  await expect(page.getByText('Spicetify extension')).toBeVisible();
  await expect(page.getByTestId('extension-offer')).toBeHidden(); // the setup of this PC comes first

  await page.route('**/api/status', async (route) => {
    const status = (await (await route.fetch()).json()) as { tailscale: object };
    await route.fulfill({
      json: {
        ...status,
        tailscale: { ...status.tailscale, signedIn: true, route: 443 },
        devices: 1,
        extension: { available: true, installed: false, connected: false, state, error: null },
      },
    });
  });
  await openPanel(page, host);
  await page.getByTestId('extension-install').click();
  expect(installs).toBe(1);
  await expect(page.getByText('Installing. The player restarts…')).toBeVisible();
  await expect(page.getByTestId('extension-offer')).toBeHidden();
});

test('without Spicetify the panel says nothing about the extension', async ({ page, host }) => {
  await openPanel(page, host);
  await expect(page.getByRole('heading', { name: 'Night Train Home' })).toBeVisible();
  await expect(page.getByText('Spicetify extension')).toHaveCount(0);
});
