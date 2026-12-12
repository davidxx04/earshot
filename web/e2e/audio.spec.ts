import type { Page } from '@playwright/test';
import { expect, test } from './host';
import { FlakyProxy } from './proxy';

interface AudioState {
  time: number;
  ahead: number;
  error: string | null;
  paused: boolean;
}

function readAudio(page: Page): Promise<AudioState> {
  return page.locator('audio').evaluate((audio: HTMLAudioElement) => ({
    time: audio.currentTime,
    ahead: audio.buffered.length ? audio.buffered.end(audio.buffered.length - 1) - audio.currentTime : 0,
    error: audio.error?.message ?? null,
    paused: audio.paused,
  }));
}

async function choose(page: Page, quality: string): Promise<void> {
  await page.getByTestId('status').click();
  await page.getByTestId(`quality-${quality}`).click();
  await page.keyboard.press('Escape');
}

for (const quality of ['max', 'high', 'saver']) {
  test(`plays ${quality} for 30 seconds without stopping`, async ({ page, host }) => {
    await host.open(page);
    await choose(page, quality);
    await page.getByTestId('listen').click();
    await expect(page.getByTestId('status')).toHaveAttribute('data-status', 'live');

    const waits = await page.locator('audio').evaluateHandle((audio: HTMLAudioElement) => {
      const counter = { waiting: 0 };
      audio.addEventListener('waiting', () => counter.waiting++);
      return counter;
    });

    const start = await readAudio(page);
    let previous = start.time;
    for (let second = 0; second < 30; second++) {
      await page.waitForTimeout(1000);
      const now = await readAudio(page);
      expect(now.error).toBeNull();
      expect(now.paused).toBe(false);
      expect(now.time, `second ${second}`).toBeGreaterThan(previous);
      expect(now.ahead).toBeLessThan(8);
      previous = now.time;
    }
    // It played in real time, give or take one second, and with little delay.
    expect(previous - start.time).toBeGreaterThan(29);
    expect((await waits.jsonValue()).waiting).toBe(0);
    expect((await readAudio(page)).ahead).toBeLessThan(quality === 'max' ? 2.2 : 1.7);

    await page.getByTestId('status').click();
    await expect(page.getByTestId('kbps')).toHaveText(/^\d+ kbps$/);
    const kbps = parseInt((await page.getByTestId('kbps').textContent())!, 10);
    console.log(`${quality}: ${kbps} kbps, ${(await readAudio(page)).ahead.toFixed(1)} s of buffer`);
    expect(kbps).toBeGreaterThan(20);
  });
}

test('the sound is High until another quality is chosen, and the choice is kept', async ({ page, host }) => {
  // A phone that had Auto, the old default, gets High too.
  await page.addInitScript(() => localStorage.getItem('earshot.quality') ?? localStorage.setItem('earshot.quality', 'auto'));
  await host.open(page);
  await page.getByTestId('settings').click();
  await expect(page.getByTestId('quality-high')).toHaveAttribute('aria-checked', 'true');
  await expect(page.getByTestId('quality-max')).toContainText('Lossless (FLAC)');
  await page.getByTestId('quality-saver').click();
  await expect(page.getByTestId('quality-saver')).toHaveAttribute('aria-checked', 'true');

  await page.reload();
  await page.getByTestId('settings').click();
  await expect(page.getByTestId('quality-saver')).toHaveAttribute('aria-checked', 'true');
});

test('changes quality without stopping', async ({ page, host }) => {
  await host.open(page);
  await choose(page, 'high');
  await page.getByTestId('listen').click();
  await expect(page.getByTestId('status')).toHaveAttribute('data-status', 'live');
  await page.waitForTimeout(3000);
  const waits = await page.locator('audio').evaluateHandle((audio: HTMLAudioElement) => {
    const counter = { waiting: 0 };
    audio.addEventListener('waiting', () => counter.waiting++);
    return counter;
  });
  for (const quality of ['max', 'saver', 'high']) {
    const before = await readAudio(page);
    await choose(page, quality);
    await page.waitForTimeout(4000);
    const after = await readAudio(page);
    expect(after.error).toBeNull();
    expect(after.time - before.time).toBeGreaterThan(3.5);
  }
  expect((await waits.jsonValue()).waiting).toBe(0);
});

test('recovers when the signal is lost without anything failing', async ({ page, host }) => {
  const proxy = await FlakyProxy.start(host.publicPort);
  await host.open(page, proxy.port);
  await page.getByTestId('listen').click();
  await expect(page.getByTestId('status')).toHaveAttribute('data-status', 'live');
  await page.waitForTimeout(2000);

  proxy.loseSignal();
  await expect(page.getByTestId('status')).not.toHaveAttribute('data-status', 'live', { timeout: 12_000 });
  // Long enough for several attempts to be hanging.
  await page.waitForTimeout(15_000);
  proxy.recoverSignal();

  const start = Date.now();
  await expect(page.getByTestId('status')).toHaveAttribute('data-status', 'live', { timeout: 30_000 });
  console.log(`back ${((Date.now() - start) / 1000).toFixed(1)} s after the signal`);
  const before = await readAudio(page);
  await page.waitForTimeout(2000);
  expect((await readAudio(page)).time - before.time).toBeGreaterThan(1.5);
  await page.close();
  await proxy.stop();
});

test('connects again by itself when the network is lost', async ({ page, host, context }) => {
  await host.open(page);
  await page.getByTestId('listen').click();
  await expect(page.getByTestId('status')).toHaveAttribute('data-status', 'live');
  await page.waitForTimeout(2000);

  // The requests in flight die and the new ones fail, as when going out of the wifi.
  await context.setOffline(true);
  await page.evaluate(() => dispatchEvent(new Event('online')));
  await expect(page.getByTestId('status')).not.toHaveAttribute('data-status', 'live', { timeout: 20_000 });
  await page.waitForTimeout(4000);
  await context.setOffline(false);
  await expect(page.getByTestId('status')).toHaveAttribute('data-status', 'live', { timeout: 15_000 });

  const before = await readAudio(page);
  await page.waitForTimeout(3000);
  const after = await readAudio(page);
  expect(after.time - before.time).toBeGreaterThan(2);
  expect(after.ahead).toBeLessThan(8);
});

test('jumps back to live when it falls behind', async ({ page, host }) => {
  await host.open(page);
  await choose(page, 'high');
  await page.getByTestId('listen').click();
  await expect(page.getByTestId('status')).toHaveAttribute('data-status', 'live');
  await page.waitForTimeout(13_000);

  // Going back in the buffer is the same as having been stuck.
  await page.locator('audio').evaluate((audio: HTMLAudioElement) => {
    audio.currentTime = Math.max(0, audio.currentTime - 9);
  });
  await expect(async () => expect((await readAudio(page)).ahead).toBeLessThan(4)).toPass({ timeout: 5000 });
  const before = await readAudio(page);
  await page.waitForTimeout(2000);
  expect((await readAudio(page)).time - before.time).toBeGreaterThan(1.5);
});

test('stops listening', async ({ page, host }) => {
  await host.open(page);
  await page.getByTestId('listen').click();
  await expect(page.getByTestId('status')).toHaveAttribute('data-status', 'live');
  await page.getByTestId('status').click();
  await page.getByTestId('stop').click();
  await expect(page.getByTestId('status')).toHaveAttribute('data-status', 'idle');
  await expect(async () => expect((await host.admin<{ listeners: number }>('GET', '/status')).listeners).toBe(0)).toPass({ timeout: 5000 });
});
