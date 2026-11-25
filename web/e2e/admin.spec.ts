import { devices, type Page } from '@playwright/test';
import { expect, test, type TestHost } from './host';

const openPanel = async (page: Page, host: TestHost, where = '') => {
  await page.goto(`${host.adminUrl}/#${host.adminToken}${where ? `&${where}` : ''}`);
  await expect(page.getByTestId('nav-overview')).toBeVisible();
};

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

test('a phone pairs with the QR, and only once', async ({ page, host, browser }) => {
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

  // It appears in the list, and removing it sends the phone back to the pairing screen.
  await page.getByTestId('nav-devices').click();
  await expect(page.getByTestId('device')).toHaveCount(1);
  await page.getByRole('button', { name: 'Remove' }).click();
  await expect(page.getByTestId('device')).toHaveCount(0);
  await expect(app.getByTestId('pair-code')).toBeVisible();
  await phone.close();
  await other.close();
});

test('a phone pairs with the code', async ({ page, host, browser }) => {
  await openPanel(page, host, 'phone');
  await page.getByTestId('new-code').click();
  const code = (await page.getByTestId('code').textContent())!;

  const phone = await browser.newContext({ ...devices['Pixel 7'], locale: 'es-ES' });
  const app = await phone.newPage();
  await app.goto(host.url);
  await expect(app.getByRole('heading', { name: 'Conecta con tu PC' })).toBeVisible();
  await app.getByTestId('pair-code').fill(code === '000000' ? '000001' : '000000');
  await app.getByTestId('pair-submit').click();
  await expect(app.getByRole('alert')).toHaveText('Ese código no vale o ha caducado. Crea otro en el PC.');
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
});

test('shows the log', async ({ page, host }) => {
  await openPanel(page, host, 'log');
  await expect(page.getByTestId('log')).toContainText('started');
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
  await phone.setOffline(false);
  await app.getByTestId('retry').click();
  await expect(app.getByTestId('title')).toBeVisible();
  await phone.close();
});
