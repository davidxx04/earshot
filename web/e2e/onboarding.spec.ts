import { devices, type Page } from '@playwright/test';
import { expect, test, type TestHost } from './host';
import { changeState, linkKind } from './tunnel';

const phone = { ...devices['Pixel 7'], locale: 'en-US' };

/** What the browser does when it is ready to install the app. Chrome only does it by itself after a while. */
async function becomeInstallable(page: Page) {
  await page.evaluate(() => {
    const event = Object.assign(new Event('beforeinstallprompt', { cancelable: true }), {
      prompt: () => {
        document.body.dataset.prompted = 'yes';
        return Promise.resolve({ outcome: 'accepted' });
      },
    });
    dispatchEvent(event);
  });
}

test.describe('installing the app', () => {
  // The tests use the app in the browser, as automation. Here the page has to believe it is a person on a phone.
  test.beforeEach(async ({ page }) => {
    await page.addInitScript(() => Object.defineProperty(navigator, 'webdriver', { get: () => false }));
  });

  test('on a phone the browser only installs the app', async ({ page, host }) => {
    const link = await host.admin<{ url: string }>('POST', '/pairing/link');
    await page.goto(link.url);
    await expect(page.getByTestId('install-screen')).toHaveAttribute('data-step', 'menu');
    await expect(page.getByTestId('install-menu')).toContainText('Install app');
    await expect(page.getByTestId('listen')).toHaveCount(0);

    await becomeInstallable(page);
    await page.getByTestId('install').click();
    await expect(page.locator('body')).toHaveAttribute('data-prompted', 'yes');
    await page.evaluate(() => dispatchEvent(new Event('appinstalled')));
    await expect(page.getByTestId('install-screen')).toHaveAttribute('data-step', 'installed');
  });

  test('the link of the QR pairs the phone before installing, so the app opens ready', async ({ page, host }) => {
    const paired = async () => (await host.admin<unknown[]>('GET', '/devices')).length;
    const before = await paired();
    const link = await host.admin<{ url: string }>('POST', '/pairing/link');
    await page.goto(link.url);
    await expect(page.getByTestId('install-screen')).toBeVisible();
    await expect.poll(paired).toBe(before + 1);
  });

  test('everything fits on a small phone', async ({ browser, host }) => {
    const context = await browser.newContext({ ...phone, viewport: { width: 360, height: 640 } });
    const page = await context.newPage();
    await page.addInitScript(() => Object.defineProperty(navigator, 'webdriver', { get: () => false }));
    await page.goto(host.url);
    await becomeInstallable(page);
    await expect(page.getByTestId('install')).toBeInViewport({ ratio: 1 });
    await context.close();
  });
});

test.describe('how the phone is connected', () => {
  for (const [connection, text] of [
    ['direct', 'Direct'],
    ['relayed', 'Relay'],
  ]) {
    test(`a ${connection} connection is shown`, async ({ page, host }) => {
      if (connection === 'relayed') {
        await linkKind(page, 'relay');
      }
      await host.open(page);
      await page.getByTestId('status').click();
      await expect(page.getByTestId('connection')).toHaveText(text!);
      // Auto leaves lossless audio for direct connections.
      await expect(page.getByTestId('quality-auto')).toContainText(connection === 'direct' ? '~380 MB/h' : '~85 MB/h');
    });
  }

  test('when it is not known, nothing is said', async ({ page, host }) => {
    await linkKind(page, 'unknown');
    await host.open(page);
    await page.getByTestId('status').click();
    await expect(page.getByTestId('buffer')).toBeVisible();
    await expect(page.getByTestId('connection')).toHaveCount(0);
    await expect(page.getByTestId('restart-pending')).toHaveCount(0);
  });

  test('a pending restart of Windows is announced', async ({ page, host }) => {
    await changeState(page, { restartPending: true });
    await host.open(page);
    await page.getByTestId('status').click();
    await expect(page.getByTestId('restart-pending')).toContainText('Windows is waiting to restart');
  });

  test('through a relay the audio that plays is not lossless', async ({ page, host }) => {
    await linkKind(page, 'relay');
    await host.open(page);
    await page.getByTestId('listen').click();
    await expect(page.getByTestId('status-quality')).toHaveText('High', { timeout: 20_000 });
  });
});

test.describe('the panel guides to connect a phone', () => {
  test.use({ viewport: { width: 1280, height: 860 }, isMobile: false, hasTouch: false });

  /** The real status of the PC, with what the test decides about the phones. */
  async function openGuide(page: Page, host: TestHost, situation: { online: boolean; devices?: number }) {
    await page.route('**/api/status', async (route) => {
      const response = await route.fetch();
      const status = (await response.json()) as { peers: object; devices: number };
      await route.fulfill({
        json: { ...status, devices: situation.devices ?? status.devices, peers: { ...status.peers, online: situation.online } },
      });
    });
    await page.goto(`${host.adminUrl}/#${host.adminToken}&phone`);
  }

  test('the code of this PC, and then the app', async ({ page, host, browser }) => {
    await openGuide(page, host, { online: true });
    const step = page.getByTestId('phone-step');
    await expect(step).toHaveAttribute('data-step', 'pair');
    const url = (await page.getByTestId('qr').getAttribute('data-url'))!;
    expect(url).toMatch(new RegExp(`^${host.url}/pair#k=[A-Za-z0-9_-]+&t=`));

    // The phone opens what the QR says, and the panel notices.
    const phone = await browser.newContext({ ...devices['Pixel 7'], locale: 'en-US' });
    const app = await phone.newPage();
    await app.goto(url);
    await expect(app.getByTestId('status')).toBeVisible();
    await expect(step).toHaveAttribute('data-step', 'done');
    await expect(page.getByText('On the phone, press Install')).toBeVisible();
    await phone.close();

    await page.getByTestId('another-phone').click();
    await expect(step).toHaveAttribute('data-step', 'pair');
    await expect(page.getByTestId('qr')).toBeVisible();
  });

  test('while phones cannot find this PC, it says so, and the code comes by itself', async ({ page, host }) => {
    const situation = { online: false };
    await openGuide(page, host, situation);
    await expect(page.getByTestId('phone-step')).toHaveAttribute('data-step', 'pc');
    await expect(page.getByTestId('qr')).toHaveCount(0);
    situation.online = true;
    await expect(page.getByTestId('qr')).toBeVisible();
  });

  test('when Windows asks for permission, the panel says so', async ({ page, host }) => {
    await page.route('**/api/setup', (route) =>
      route.fulfill({
        json: {
          running: true,
          steps: [{ id: 'cable16', title: 'Only one cable', plan: '', state: 'running', message: 'Waiting', link: null }],
        },
      }),
    );
    await page.goto(`${host.adminUrl}/#${host.adminToken}&setup`);
    const ask = page.getByTestId('setup-ask');
    await expect(ask).toHaveAttribute('data-step', 'cable16');
    await expect(ask).toContainText('Windows will ask for permission');
    await expect(page.getByTestId('install-all')).toBeDisabled();
  });
});
