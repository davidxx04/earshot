import type { CDPSession, Page } from '@playwright/test';
import { WebSocket } from 'ws';
import { expect, test } from './host';
import { TestWindow } from './testWindow';

// These tests move the mouse and write for real, but only inside of a window of their own: the host refuses to see any other.
test.use({ hostSettings: { args: ['--test-source', 'sine', '--remote-only', 'Earshot.TestWindow'], bridge: false } });

let target: TestWindow;

test.beforeEach(async ({ host }) => {
  target = await TestWindow.open();
  // Every test starts without a remembered program.
  await host.admin('PUT', '/config', { ...(await host.admin<object>('GET', '/config')), targetProcess: null });
});

test.afterEach(async () => {
  const strays = target.strays();
  await target.close();
  expect(strays, 'events outside of the target window').toEqual([]);
});

async function openRemote(page: Page): Promise<void> {
  await page.getByTestId('remote').click();
  await expect(page.getByTestId('window-picker')).toBeVisible();
  await page.getByRole('button', { name: 'Earshot.TestWindow' }).click();
  await waitLive(page);
}

async function waitLive(page: Page): Promise<void> {
  await expect(page.getByTestId('remote-view')).toHaveAttribute('data-phase', 'live', { timeout: 20_000 });
  await expect.poll(() => frames(page)).toBeGreaterThan(0);
}

const frames = (page: Page) => page.getByTestId('screen').evaluate((c: HTMLCanvasElement) => Number(c.dataset.frames ?? 0));

/** Color of a point of the picture, as the phone has decoded it. */
const color = (page: Page, at: { x: number; y: number }) =>
  page.getByTestId('screen').evaluate((c: HTMLCanvasElement, p) => {
    const copy = new OffscreenCanvas(c.width, c.height);
    const context = copy.getContext('2d')!;
    context.drawImage(c, 0, 0);
    return [...context.getImageData(Math.floor(p.x * c.width), Math.floor(p.y * c.height), 1, 1).data.slice(0, 3)];
  }, at);

/** Where a point of the window is on the screen of the phone. */
async function locate(page: Page, at: { x: number; y: number }): Promise<{ x: number; y: number }> {
  const box = (await page.getByTestId('screen').boundingBox())!;
  return { x: box.x + at.x * box.width, y: box.y + at.y * box.height };
}

async function tap(page: Page, at: { x: number; y: number }): Promise<void> {
  const { x, y } = await locate(page, at);
  await page.touchscreen.tap(x, y);
}

const touch = (cdp: CDPSession, type: 'touchStart' | 'touchMove' | 'touchEnd', points: { x: number; y: number }[]) =>
  cdp.send('Input.dispatchTouchEvent', { type, touchPoints: points.map((p, id) => ({ ...p, id })) });

async function drag(page: Page, from: { x: number; y: number }, dx: number, dy: number): Promise<void> {
  const cdp = await page.context().newCDPSession(page);
  const start = await locate(page, from);
  await touch(cdp, 'touchStart', [start]);
  for (let step = 1; step <= 10; step++) {
    await touch(cdp, 'touchMove', [{ x: start.x + (dx * step) / 10, y: start.y + (dy * step) / 10 }]);
    await page.waitForTimeout(16);
  }
  await touch(cdp, 'touchEnd', []);
}

test('it is off until somebody opens it, and off again when it is closed', async ({ page, host }) => {
  await host.open(page);
  const active = async () => (await host.admin<{ remoteView: boolean }>('GET', '/status')).remoteView;
  expect(await active()).toBe(false);
  await openRemote(page);
  expect(await active()).toBe(true);
  expect((await host.admin<{ encoder: string }>('GET', '/status')).encoder).toMatch(/264/);
  await page.getByTestId('close-remote').click();
  await expect.poll(active).toBe(false);
  await expect(page.getByTestId('title')).toBeVisible();
});

test('shows the content of the window, without its title bar', async ({ page, host }) => {
  await host.open(page);
  await openRemote(page);
  const size = await page.getByTestId('screen').evaluate((c: HTMLCanvasElement) => [c.width, c.height]);
  expect(size[0]! / size[1]!).toBeCloseTo(560 / 400, 1);
  const [r, g, b] = await color(page, target.point('pad'));
  expect(Math.abs(r! - 30)).toBeLessThan(14);
  expect(Math.abs(g! - 90)).toBeLessThan(14);
  expect(Math.abs(b! - 120)).toBeLessThan(14);
});

test('a tap is a click', async ({ page, host }) => {
  await host.open(page);
  await openRemote(page);
  await tap(page, target.point('button'));
  await expect.poll(() => target.events('button').length).toBe(1);
  await page.waitForTimeout(500);
  expect(target.events('button')).toHaveLength(1);
});

test('taps land where they are made', async ({ page, host }) => {
  await host.open(page);
  await openRemote(page);
  // Near the edges of a small control, where a wrong scale would miss.
  for (const [x, y] of [[0.04, 0.1], [0.96, 0.1], [0.04, 0.9], [0.96, 0.9]] as const) {
    const before = target.events('button').length;
    await tap(page, target.point('button', x, y));
    await expect.poll(() => target.events('button').length, `${x},${y}`).toBe(before + 1);
    await page.waitForTimeout(300);
  }
  const before = target.events('button').length;
  await tap(page, target.point('button', 1.06, 0.5)); // just outside
  await page.waitForTimeout(700);
  expect(target.events('button')).toHaveLength(before);
});

test('a double tap is a double click', async ({ page, host }) => {
  await host.open(page);
  await openRemote(page);
  await tap(page, target.point('pad'));
  await page.waitForTimeout(80);
  await tap(page, target.point('pad'));
  await expect.poll(() => target.events('padDouble').length).toBe(1);
  await page.waitForTimeout(500);
  expect(target.events('pad').map((e) => e.clicks)).toEqual([1, 2]);

  // And on a list, which is how something is played.
  await tap(page, target.point('list', 0.4, 0.1));
  await page.waitForTimeout(80);
  await tap(page, target.point('list', 0.4, 0.1));
  await expect.poll(() => target.events('listDouble').length).toBe(1);
});

test('a long press is a right click', async ({ page, host }) => {
  await host.open(page);
  await openRemote(page);
  const cdp = await page.context().newCDPSession(page);
  const at = await locate(page, target.point('pad'));
  await touch(cdp, 'touchStart', [at]);
  await page.waitForTimeout(700);
  await touch(cdp, 'touchEnd', []);
  await expect.poll(() => target.events('pad').map((e) => e.button)).toEqual(['Right']);
});

test('dragging scrolls in the natural direction', async ({ page, host }) => {
  await host.open(page);
  await openRemote(page);
  await drag(page, target.point('list', 0.5, 0.8), 0, -90);
  await expect.poll(() => target.events('wheel').length).toBeGreaterThan(0);
  expect(target.events('wheel').every((e) => (e.delta as number) < 0)).toBe(true);
  const down = target.events('wheel').length;
  await drag(page, target.point('list', 0.5, 0.3), 0, 90);
  await expect.poll(() => target.events('wheel').slice(down).some((e) => (e.delta as number) > 0)).toBe(true);
  expect(target.events('selected')).toEqual([]);
});

test('writes in the text box', async ({ page, host }) => {
  await host.open(page);
  await openRemote(page);
  await tap(page, target.point('text'));
  await page.waitForTimeout(400);
  await page.getByTestId('keyboard').click();
  await page.keyboard.insertText('canción ñ');
  await expect.poll(() => target.events('text').at(-1)?.value).toBe('canción ñ');
  await page.keyboard.press('Backspace');
  await page.keyboard.insertText('🎵');
  await expect.poll(() => target.events('text').at(-1)?.value).toBe('canción 🎵');

  await page.getByTestId('key-backspace').click();
  await expect.poll(() => target.events('text').at(-1)?.value).not.toBe('canción 🎵');
  await page.getByTestId('key-enter').click();
  await page.getByTestId('key-escape').click();
  await expect.poll(() => target.events('escape').length).toBe(1);
  expect(target.events('key').map((e) => e.key)).toEqual(expect.arrayContaining(['Back', 'Enter', 'Escape']));
});

test('with zoom, taps still land where they are made', async ({ page, host }) => {
  await host.open(page);
  await openRemote(page);
  const cdp = await page.context().newCDPSession(page);
  const center = await locate(page, target.point('button'));
  const fingers = (distance: number) => [
    { x: center.x - distance, y: center.y },
    { x: center.x + distance, y: center.y },
  ];
  await touch(cdp, 'touchStart', fingers(20));
  for (let distance = 24; distance <= 60; distance += 6) {
    await touch(cdp, 'touchMove', fingers(distance));
  }
  await touch(cdp, 'touchEnd', []);
  await expect(page.getByTestId('reset-zoom')).toBeEnabled();
  await page.waitForTimeout(400);
  expect(target.all().filter((e) => ['button', 'pad', 'wheel'].includes(e.e ?? ''))).toEqual([]);

  await tap(page, target.point('button', 0.6, 0.6));
  await expect.poll(() => target.events('button').length).toBe(1);

  await page.getByTestId('reset-zoom').click();
  await expect(page.getByTestId('reset-zoom')).toBeDisabled();
  await tap(page, target.point('button', 0.2, 0.2));
  await expect.poll(() => target.events('button').length).toBe(2);
});

test('touching outside of the window does nothing', async ({ page, host }) => {
  await host.open(page);
  await openRemote(page);
  const box = (await page.getByTestId('screen').boundingBox())!;
  await page.touchscreen.tap(box.x + box.width / 2, box.y - 40);
  await page.touchscreen.tap(box.x + box.width / 2, box.y + box.height + 40);
  // Not even if somebody writes the messages by hand, with the token of the phone.
  const { device } = JSON.parse((await page.evaluate(() => localStorage.getItem('earshot.host')))!) as { device: string };
  const origin = `http://127.0.0.1:${host.publicPort}`;
  const socket = new WebSocket(`ws://127.0.0.1:${host.publicPort}/api/remote/ws`, { headers: { origin, cookie: `__Host-earshot=${device}` } });
  await new Promise((done, fail) => socket.once('open', done).once('error', fail));
  socket.send(JSON.stringify({ type: 'start', window: null, metered: false, jpeg: true }));
  for (const [x, y] of [[-0.1, 0.5], [1.1, 0.5], [0.5, -0.2], [0.5, 7], [1e9, -1e9]]) {
    for (const type of ['tap', 'doubleTap', 'longPress', 'scroll']) {
      socket.send(JSON.stringify({ type, x, y, dx: 0.1, dy: 0.1 }));
    }
  }
  await page.waitForTimeout(1500);
  socket.close();
  expect(target.all().filter((e) => e.e !== 'ready' && e.e !== 'did')).toEqual([]);
});

test('sends nothing while the window does not change', async ({ page, host }) => {
  await host.open(page);
  await openRemote(page);
  await tap(page, target.point('button')); // takes the focus out of the text box, whose cursor blinks
  // Windows itself can still change something (the color of a button that is not under the mouse any more, for example).
  // After that, not a single picture.
  await expect(async () => {
    const before = await frames(page);
    await page.waitForTimeout(3000);
    expect((await frames(page)) - before).toBe(0);
  }).toPass({ timeout: 25_000 });

  await target.do('red');
  await expect.poll(async () => (await color(page, target.point('pad')))[0]).toBeGreaterThan(200);
});

test('follows the movement', async ({ page, host }) => {
  await host.open(page);
  await openRemote(page);
  await target.do('animate');
  await page.waitForTimeout(1000);
  const before = await frames(page);
  await page.waitForTimeout(3000);
  const perSecond = ((await frames(page)) - before) / 3;
  console.log(`${perSecond.toFixed(1)} frames per second`);
  expect(perSecond).toBeGreaterThan(10);
  expect(perSecond).toBeLessThan(33);
});

test('the quality of the picture is chosen in the view', async ({ page, host }) => {
  await host.open(page);
  await openRemote(page);
  await page.getByTestId('picture-quality').click();
  await expect(page.getByTestId('picture-auto')).toHaveAttribute('aria-checked', 'true');
  await expect(page.getByTestId('picture-saver')).toContainText('1280');
  await page.getByTestId('picture-saver').click();
  await expect(page.getByTestId('picture-qualities')).toBeHidden();
  // The encoder starts again with the new quality, and the pictures keep coming.
  await target.do('animate');
  const before = await frames(page);
  await expect.poll(() => frames(page)).toBeGreaterThan(before + 10);
  await page.getByTestId('picture-quality').click();
  await expect(page.getByTestId('picture-saver')).toHaveAttribute('aria-checked', 'true');
});

test('in the background it stops sending, and comes back at once', async ({ page, host }) => {
  await host.open(page);
  await openRemote(page);
  await target.do('animate');
  await expect.poll(() => frames(page)).toBeGreaterThan(20);
  const setVisibility = (state: string) =>
    page.evaluate((s) => {
      Object.defineProperty(document, 'visibilityState', { value: s, configurable: true });
      document.dispatchEvent(new Event('visibilitychange'));
    }, state);

  await setVisibility('hidden');
  await page.waitForTimeout(500);
  const paused = await frames(page);
  await page.waitForTimeout(2000);
  expect((await frames(page)) - paused).toBeLessThanOrEqual(1);
  expect((await host.admin<{ remoteView: boolean }>('GET', '/status')).remoteView).toBe(true);

  await setVisibility('visible');
  await expect.poll(() => frames(page), { timeout: 3000 }).toBeGreaterThan(paused + 5);
});

test('follows the window when it changes size', async ({ page, host }) => {
  await host.open(page);
  await openRemote(page);
  const size = () => page.getByTestId('screen').evaluate((c: HTMLCanvasElement) => c.width);
  const before = await size();
  await target.do('grow');
  await expect.poll(size).toBeGreaterThan(before);
  await target.do('shrink');
  await expect.poll(size).toBe(before);
  await tap(page, target.point('button'));
  await expect.poll(() => target.events('button').length).toBe(1);
});

test('remembers the program, and restores the window if it is minimized', async ({ page, host }) => {
  await host.open(page);
  await openRemote(page);
  await page.getByTestId('close-remote').click();
  await target.do('minimize');
  // The second time it goes straight to the window.
  await page.getByTestId('remote').click();
  await waitLive(page);
  await tap(page, target.point('button'));
  await expect.poll(() => target.events('button').length).toBe(1);
});

test('brings back a window that is outside of every monitor', async ({ page, host }) => {
  await host.open(page);
  await openRemote(page);
  await page.getByTestId('close-remote').click();
  await target.do('offscreen');
  await page.getByTestId('remote').click();
  await waitLive(page);
  await tap(page, target.point('button'));
  await expect.poll(() => target.events('button').length).toBe(1);
});

test('says that the window was closed', async ({ page, host }) => {
  await host.open(page);
  await openRemote(page);
  await target.do('close').catch(() => undefined);
  await expect(page.getByTestId('remote-ended')).toHaveText('The window was closed on the PC.');
});

test('only one phone at a time', async ({ page, host, browser }) => {
  await host.open(page);
  await openRemote(page);
  const other = await browser.newPage();
  await host.open(other);
  await other.getByTestId('remote').click();
  await waitLive(other);
  await expect(page.getByTestId('remote-ended')).toHaveText('Another device opened the remote view.');
  await other.close();
});

test('recovers when the signal is lost without anything failing', async ({ page, host }) => {
  await host.open(page);
  await openRemote(page);
  await host.loseSignal();
  await expect(page.getByTestId('remote-view')).toHaveAttribute('data-phase', 'lost', { timeout: 20_000 });
  await host.loseSignal(false);
  await expect(page.getByTestId('remote-view')).toHaveAttribute('data-phase', 'live', { timeout: 30_000 });
  await tap(page, target.point('button'));
  await expect.poll(() => target.events('button').length).toBe(1);
  await page.close();
});

test('the back button closes it', async ({ page, host }) => {
  await host.open(page);
  await openRemote(page);
  await page.goBack();
  await expect(page.getByTestId('remote-view')).toBeHidden();
  await expect(page.getByTestId('title')).toBeVisible();
});

test('without WebCodecs it uses JPEG', async ({ page, host }) => {
  await page.addInitScript(() => {
    delete (globalThis as { VideoDecoder?: unknown }).VideoDecoder;
  });
  await host.open(page);
  await openRemote(page);
  const [, g] = await color(page, target.point('pad'));
  expect(Math.abs(g! - 90)).toBeLessThan(14);
  await tap(page, target.point('button'));
  await expect.poll(() => target.events('button').length).toBe(1);
});

test('it also works with windows that do not know about DPI', async ({ page, host }) => {
  await target.close();
  target = await TestWindow.open('--dpi-unaware');
  await host.open(page);
  await openRemote(page);
  for (const [x, y] of [[0.05, 0.1], [0.95, 0.9]] as const) {
    const before = target.events('button').length;
    await tap(page, target.point('button', x, y));
    await expect.poll(() => target.events('button').length, `${x},${y}`).toBe(before + 1);
    await page.waitForTimeout(300);
  }
});

test('while the PC is locked, the remote view explains it', async ({ page, host }) => {
  await host.open(page);
  await openRemote(page);
  await host.admin('POST', '/test/locked/on');
  await expect(page.getByTestId('remote-locked')).toContainText('The PC is locked', { timeout: 5000 });
  await host.admin('POST', '/test/locked/off');
  await expect(page.getByTestId('remote-locked')).toHaveCount(0, { timeout: 5000 });
  await waitLive(page);
  await page.getByTestId('close-remote').click();
  await expect(page.getByTestId('remote-view')).toHaveCount(0);
});
