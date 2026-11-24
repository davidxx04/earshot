import type { Page } from '@playwright/test';
import { FakePlayer } from './fakePlayer';
import { expect, test } from './host';

// The source is silent on purpose: it is the hard case for keeping the stream alive.
test.use({ hostSettings: { args: ['--test-source', 'silence'], bridge: true } });

let player: FakePlayer;

test.beforeEach(async ({ page, host }) => {
  player = await FakePlayer.connect(host.bridgePort);
  await host.open(page);
  await expect(page.getByTestId('title')).toHaveText('Paper Lanterns');
});

test.afterEach(() => player.close());

const sessionState = (page: Page) => page.evaluate(() => navigator.mediaSession.playbackState);

test('shows what the player says', async ({ page }) => {
  await expect(page.getByTestId('credits')).toHaveText('Ida Solberg · Small Fires');
  await expect(page.getByTestId('progress')).toContainText('3:20');
  await expect(page.getByTestId('like')).toBeVisible();
  await expect(page.getByTestId('like-hint')).toBeHidden();

  player.set('TITLE', 'Another title');
  await expect(page.getByTestId('title')).toHaveText('Another title');
});

test('the like goes to the player and comes back', async ({ page }) => {
  const like = page.getByTestId('like');
  await expect(like).toHaveAttribute('aria-pressed', 'false');
  await like.click();
  // At once, without waiting for the player.
  await expect(like).toHaveAttribute('aria-pressed', 'true', { timeout: 200 });
  await expect.poll(() => player.orders).toContain('TOGGLE_THUMBS_UP');
  expect(player.state.RATING).toBe('5');

  await page.waitForTimeout(3000); // longer than the optimistic time
  await expect(like).toHaveAttribute('aria-pressed', 'true');

  await like.click();
  await expect.poll(() => player.state.RATING).toBe('0');
  await expect(like).toHaveAttribute('aria-pressed', 'false');
});

test('a like given on the PC appears on the phone', async ({ page }) => {
  player.set('RATING', '5');
  await expect(page.getByTestId('like')).toHaveAttribute('aria-pressed', 'true');
});

test('the heart goes back if the player refuses the like', async ({ page }) => {
  player.stubborn = true;
  const like = page.getByTestId('like');
  await like.click();
  await expect(like).toHaveAttribute('aria-pressed', 'true', { timeout: 200 });
  await expect(like).toHaveAttribute('aria-pressed', 'false', { timeout: 5000 });
});

test('the optimistic heart does not stick to the next track', async ({ page }) => {
  await page.getByTestId('like').click();
  await page.getByLabel('Next').click();
  await expect(page.getByTestId('title')).toHaveText('Salt on the Window');
  await expect(page.getByTestId('like')).toHaveAttribute('aria-pressed', 'false');
});

test('every control reaches the player', async ({ page }) => {
  await page.getByLabel('Next').click();
  await expect(page.getByTestId('title')).toHaveText('Salt on the Window');
  await page.getByLabel('Previous').click();
  await expect(page.getByTestId('title')).toHaveText('Paper Lanterns');

  await page.getByLabel('Shuffle').click();
  await expect(page.getByLabel('Shuffle')).toHaveAttribute('aria-pressed', 'true');
  await page.getByLabel('Repeat').click();
  await expect(page.getByLabel('Repeat')).toHaveAttribute('data-repeat', 'all');
  await page.getByLabel('Repeat').click();
  await expect(page.getByLabel('Repeat')).toHaveAttribute('data-repeat', 'one');

  await page.getByLabel('Volume').fill('30');
  await expect.poll(() => player.state.VOLUME).toBe('30');
  await page.getByLabel('Position').fill('100');
  await expect.poll(() => player.state.POSITION).toBe('1:40');
  await expect(page.getByTestId('progress')).toContainText('1:40');
});

test('listening plays the player, and the stream stays alive while paused', async ({ page }) => {
  await page.getByTestId('listen').click();
  await expect.poll(() => player.state.STATE).toBe('PLAYING');
  await expect(page.getByTestId('status')).toHaveAttribute('data-status', 'live');
  await expect.poll(() => sessionState(page)).toBe('playing');

  await page.getByTestId('play').click();
  await expect.poll(() => player.state.STATE).toBe('PAUSED');
  await expect.poll(() => sessionState(page)).toBe('paused');

  // Paused on the PC, and the <audio> of the phone keeps going (with silence) for as long as needed.
  const audio = page.locator('audio');
  const start = await audio.evaluate((a: HTMLAudioElement) => a.currentTime);
  await page.waitForTimeout(12_000);
  const after = await audio.evaluate((a: HTMLAudioElement) => ({ time: a.currentTime, paused: a.paused }));
  expect(after.paused).toBe(false);
  expect(after.time - start).toBeGreaterThan(11);
  await expect(page.getByTestId('status')).toHaveAttribute('data-status', 'live');

  await page.getByTestId('play').click();
  await expect.poll(() => player.state.STATE).toBe('PLAYING');
  await expect.poll(() => sessionState(page)).toBe('playing');
});

test('the lock screen has the track and its buttons work', async ({ page }) => {
  // Collects the handlers the app registers, which is what the notification and the headphones call.
  await page.addInitScript(() => {
    const handlers: Record<string, unknown> = {};
    const original = navigator.mediaSession.setActionHandler.bind(navigator.mediaSession);
    navigator.mediaSession.setActionHandler = (action, handler) => {
      handlers[action] = handler;
      original(action, handler);
    };
    Object.assign(window, { handlers });
  });
  await page.reload();
  await page.getByTestId('listen').click();
  await expect.poll(() => player.state.STATE).toBe('PLAYING');
  await expect.poll(() => page.evaluate(() => navigator.mediaSession.metadata?.title)).toBe('Paper Lanterns');
  expect(await page.evaluate(() => navigator.mediaSession.metadata?.artist)).toBe('Ida Solberg');

  const press = (action: string, details: object = {}) =>
    page.evaluate(([a, d]) => (window as unknown as { handlers: Record<string, (d: unknown) => void> }).handlers[a]!(d), [action, details] as const);

  await press('nexttrack');
  await expect.poll(() => page.evaluate(() => navigator.mediaSession.metadata?.title)).toBe('Salt on the Window');
  await press('previoustrack');
  await expect.poll(() => player.orders).toContain('PREVIOUS');
  await press('seekto', { seekTime: 50 });
  await expect.poll(() => player.orders).toContain('SET_POSITION 50:0.25');
  await press('pause');
  await expect.poll(() => player.state.STATE).toBe('PAUSED');
  await press('play');
  await expect.poll(() => player.state.STATE).toBe('PLAYING');
});

test('if the system pauses the audio, the player is paused too', async ({ page }) => {
  await page.getByTestId('listen').click();
  await expect(page.getByTestId('status')).toHaveAttribute('data-status', 'live');
  await expect.poll(() => player.state.STATE).toBe('PLAYING');
  await page.locator('audio').evaluate((a: HTMLAudioElement) => a.pause()); // a call, or the headphones unplugged
  await expect.poll(() => player.state.STATE).toBe('PAUSED');

  await page.getByTestId('play').click();
  await expect.poll(() => player.state.STATE).toBe('PLAYING');
  await expect.poll(() => page.locator('audio').evaluate((a: HTMLAudioElement) => a.paused)).toBe(false);
  await expect(page.getByTestId('status')).toHaveAttribute('data-status', 'live');
});

test('without a player on the bridge there is no like', async ({ page }) => {
  player.close();
  await expect(page.getByTestId('title')).toHaveText('Night Train Home');
  await expect(page.getByTestId('like')).toBeHidden();
  await expect(page.getByTestId('like-hint')).toHaveText('Connect your player via WebNowPlaying to enable likes');
  await expect(page.getByLabel('Volume')).toBeHidden();

  // And now there are several sessions to choose from.
  await page.getByTestId('status').click();
  await page.getByRole('radio', { name: 'Fake browser' }).click();
  await expect(page.getByRole('radio', { name: 'Fake browser' })).toHaveAttribute('aria-checked', 'true');
});

test('says why the music stopped when the connection was lost', async ({ page, host }) => {
  await host.admin('PUT', '/config', { ...(await host.admin<object>('GET', '/config')), graceSeconds: 5 });
  await page.getByTestId('listen').click();
  await expect.poll(() => player.state.STATE).toBe('PLAYING');
  const other = await page.context().newPage();
  await page.close();
  await expect.poll(() => player.state.STATE, { timeout: 20_000 }).toBe('PAUSED');

  await other.goto(host.url);
  await expect(other.getByRole('status')).toHaveText('Paused because the connection was lost');
  await other.getByTestId('listen').click();
  await expect.poll(() => player.state.STATE).toBe('PLAYING');
  await expect(other.getByRole('status')).toBeHidden();
});
