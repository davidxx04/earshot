import { devices, type Page } from '@playwright/test';
import { expect, test, type TestHost } from './host';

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

/** Changes what the PC says about itself on its way to the phone. */
async function changeState(page: Page, changes: object) {
  await page.routeWebSocket(/\/api\/ws/, (socket) => {
    const server = socket.connectToServer();
    server.onMessage((message) => {
      const parsed = JSON.parse(message.toString()) as { type: string };
      socket.send(JSON.stringify(parsed.type === 'state' ? { ...parsed, ...changes } : parsed));
    });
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
      await changeState(page, { connection });
      await host.open(page);
      await page.getByTestId('status').click();
      await expect(page.getByTestId('connection')).toHaveText(`Connection: ${text}`);
      // The sound is High whatever the connection.
      await expect(page.getByTestId('quality-high')).toHaveAttribute('aria-checked', 'true');
    });
  }

  test('when it is not known, nothing is said', async ({ page, host }) => {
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

  test('the settings say which PC this is', async ({ page, host }) => {
    await host.open(page);
    await page.getByTestId('settings').click();
    await expect(page.getByTestId('host-name')).not.toBeEmpty();
    await expect(page.getByTestId('host-name')).not.toHaveText('–');
  });
});

test('while the PC is locked, the remote view explains it', async ({ page, host }) => {
  let toPhone: ((message: string) => void) | undefined;
  const fromPhone: string[] = [];
  await page.route('**/api/remote/windows', (route) =>
    route.fulfill({ json: [{ id: '1', processName: 'player', title: 'Player', selected: true }] }),
  );
  await page.routeWebSocket(/\/api\/remote\/ws/, (socket) => {
    toPhone = (message) => socket.send(message);
    socket.onMessage((message) => {
      fromPhone.push((JSON.parse(message.toString()) as { type: string }).type);
      if (fromPhone.length === 1) {
        socket.send('{"type":"started","title":"Player","process":"player"}');
        socket.send('{"type":"locked","value":true}');
      }
    });
  });
  await host.open(page);
  await page.getByTestId('remote').click();
  await expect(page.getByTestId('remote-locked')).toContainText('The PC is locked');
  expect(fromPhone).toEqual(['start']);

  toPhone!('{"type":"locked","value":false}');
  await expect(page.getByTestId('remote-locked')).toHaveCount(0);
  await page.getByTestId('close-remote').click();
  await expect(page.getByTestId('remote-view')).toHaveCount(0);
});

test.describe('the panel guides to connect a phone', () => {
  test.use({ viewport: { width: 1280, height: 860 }, isMobile: false, hasTouch: false });

  /** A PC that is ready, as Tailscale would say it, while the test decides what happens with the phone. */
  async function openGuide(page: Page, host: TestHost, situation: { phones: object[]; devices: number; route: number | null }) {
    await page.route('**/api/status', async (route) => {
      const response = await route.fetch();
      const status = (await response.json()) as { tailscale: object };
      await route.fulfill({
        json: {
          ...status,
          devices: situation.devices,
          tailscale: {
            ...status.tailscale,
            installed: true,
            signedIn: true,
            dnsName: 'laptop.tail1234.ts.net',
            account: 'someone@example.com',
            route: situation.route,
            phones: situation.phones,
          },
        },
      });
    });
    await page.goto(`${host.adminUrl}/#${host.adminToken}&phone`);
  }

  test('first Tailscale, then the code of this PC, and then the app', async ({ page, host }) => {
    const situation = { phones: [{ name: 'pixel', online: false }] as object[], devices: 0, route: 443 };
    await openGuide(page, host, situation);
    const step = page.getByTestId('phone-step');
    await expect(step).toHaveAttribute('data-step', 'tailscale');
    await expect(page.getByTestId('tailscale-qr')).toContainText('sign in with someone@example.com');
    await expect(page.getByTestId('tailscale-qr').getByAltText('QR')).toBeVisible();
    await expect(page.getByTestId('qr')).toHaveCount(0);
    // The second code is announced from the start, and closed.
    await expect(page.getByTestId('earshot-qr')).toHaveAttribute('data-state', 'locked');
    await expect(page.getByTestId('earshot-qr')).toContainText('Code 2 of 2');

    situation.phones = [{ name: 'pixel', online: true }];
    await expect(step).toHaveAttribute('data-step', 'pair');
    // The first one is done and its picture is gone, so only one code can be scanned at a time.
    await expect(page.getByTestId('tailscale-qr')).toHaveAttribute('data-state', 'done');
    await expect(page.getByAltText('QR')).toHaveCount(1);
    await expect(page.getByTestId('earshot-qr')).toContainText('This is a new code');
    const code = await page.getByTestId('qr').getAttribute('data-url');

    // If the phone goes away for a moment, the code it is about to scan stays.
    situation.phones = [];
    await page.waitForResponse('**/api/status');
    await page.waitForResponse('**/api/status');
    await expect(step).toHaveAttribute('data-step', 'pair');
    expect(await page.getByTestId('qr').getAttribute('data-url')).toBe(code);

    situation.devices = 1;
    await expect(step).toHaveAttribute('data-step', 'done');
    await expect(page.getByText('On the phone, press Install')).toBeVisible();

    await page.getByTestId('another-phone').click();
    await expect(step).toHaveAttribute('data-step', 'pair');
    await expect(page.getByTestId('qr')).toBeVisible();
  });

  test('a phone that already has Tailscale goes straight to the code', async ({ page, host }) => {
    await openGuide(page, host, { phones: [], devices: 0, route: 443 });
    await page.getByTestId('skip-tailscale').click();
    await expect(page.getByTestId('qr')).toBeVisible();
  });

  test('when Tailscale opens a page, the panel says what to press there', async ({ page, host }) => {
    const link = 'https://login.tailscale.com/f/serve?node=abc';
    await page.route('**/api/setup', (route) =>
      route.fulfill({
        json: {
          running: true,
          steps: [
            { id: 'tailscale', title: 'Tailscale', plan: '', state: 'done', message: '', link: null },
            { id: 'serve', title: 'Remote access', plan: '', state: 'running', message: 'Waiting', link },
          ],
        },
      }),
    );
    await page.goto(`${host.adminUrl}/#${host.adminToken}&setup`);
    const ask = page.getByTestId('setup-ask');
    await expect(ask).toHaveAttribute('data-step', 'serve');
    await expect(ask).toContainText('press the button that enables Serve');
    await expect(ask.getByRole('link', { name: 'Open the page' })).toHaveAttribute('href', link);
    await expect(page.getByTestId('install-all')).toBeDisabled();
  });

  test('if this PC is not ready, it goes to the setup', async ({ page, host }) => {
    await openGuide(page, host, { phones: [{ name: 'pixel', online: true }], devices: 0, route: null });
    await expect(page.getByTestId('phone-step')).toHaveAttribute('data-step', 'pc');
    await page.getByTestId('go-setup').click();
    await expect(page.getByTestId('install-all')).toBeVisible();
  });
});
