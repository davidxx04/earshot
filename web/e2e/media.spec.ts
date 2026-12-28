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

const readAudio = (page: Page) =>
  page.locator('audio').evaluate((a: HTMLAudioElement) => ({
    time: a.currentTime,
    paused: a.paused,
    ahead: a.buffered.length ? a.buffered.end(a.buffered.length - 1) - a.currentTime : 0,
  }));

test('shows what the player says', async ({ page }) => {
  await expect(page.getByTestId('credits')).toHaveText('Ida Solberg – Small Fires');
  await expect(page.getByTestId('progress')).toContainText('3:20');
  await expect(page.getByTestId('like')).toBeVisible();
  // Likes work, but without the Earshot extension there are no playlists or search: the phone suggests it.
  await expect(page.getByTestId('extension-hint')).toHaveText('Using Spicetify? Add the Earshot extension for likes, playlists and search. How to install');
  await expect(page.getByTestId('extension-hint').getByRole('link')).toHaveAttribute(
    'href',
    'https://github.com/davidxx04/earshot-spicetify#install',
  );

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

  // The volume is the one of the phone: there is no slider for the player.
  await expect(page.getByLabel('Volume')).toHaveCount(0);
  await page.getByLabel('Position').fill('100');
  await expect.poll(() => player.state.POSITION).toBe('1:40');
  await expect(page.getByTestId('progress')).toContainText('1:40');
});

test('pausing is silent at once, the stream stays alive, and playing again starts from live', async ({ page, host }) => {
  await page.getByTestId('listen').click();
  await expect.poll(() => player.state.STATE).toBe('PLAYING');
  await expect(page.getByTestId('status')).toHaveAttribute('data-status', 'live');
  await expect.poll(() => sessionState(page)).toBe('playing');

  // Silent here before the PC has even heard of it.
  player.stubborn = true;
  await page.getByTestId('play').click();
  expect((await readAudio(page)).paused).toBe(true);
  player.stubborn = false;
  player.set('STATE', 'PAUSED');
  await expect.poll(() => sessionState(page)).toBe('paused');

  // The stream goes on, and the position follows live, so nothing piles up.
  await page.waitForTimeout(6000);
  const during = await readAudio(page);
  expect(during.paused).toBe(true);
  expect(during.ahead).toBeLessThan(2.2);
  expect((await host.admin<{ listeners: number }>('GET', '/status')).listeners).toBe(1);

  await page.getByTestId('play').click();
  await expect.poll(() => player.state.STATE).toBe('PLAYING');
  await expect.poll(() => sessionState(page)).toBe('playing');
  const start = await readAudio(page);
  expect(start.paused).toBe(false);
  expect(start.ahead).toBeLessThan(2.2);
  await page.waitForTimeout(2000);
  expect((await readAudio(page)).time - start.time).toBeGreaterThan(1.5);
});

test('after a pause here, the phone sounds again when the PC plays by itself', async ({ page }) => {
  await page.getByTestId('listen').click();
  await expect.poll(() => player.state.STATE).toBe('PLAYING');
  await page.getByTestId('play').click();
  await expect.poll(() => player.state.STATE).toBe('PAUSED');
  expect((await readAudio(page)).paused).toBe(true);

  player.set('STATE', 'PLAYING'); // somebody pressed play on the PC
  await expect.poll(async () => (await readAudio(page)).paused).toBe(false);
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
  // The <audio> follows the lock screen, so what it shows is what really happens.
  await press('pause');
  await expect.poll(() => player.state.STATE).toBe('PAUSED');
  expect((await readAudio(page)).paused).toBe(true);
  await expect.poll(() => sessionState(page)).toBe('paused');
  await press('play');
  await expect.poll(() => player.state.STATE).toBe('PLAYING');
  await expect.poll(async () => (await readAudio(page)).paused).toBe(false);
  await expect.poll(() => sessionState(page)).toBe('playing');
  await page.waitForTimeout(3000);
  expect(player.state.STATE).toBe('PLAYING');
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
  await expect(page.getByTestId('extension-hint')).toHaveText('Using Spicetify? Add the Earshot extension for likes, playlists and search. How to install');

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

test('a title too long for the screen slides, and a short one stays still', async ({ page }) => {
  await expect(page.getByTestId('title')).not.toHaveClass(/moving/);
  player.set('TITLE', 'A Title So Long That It Never Fits On The Screen Of A Phone (Live At The Old Station, Deluxe Edition)');
  const title = page.getByTestId('title');
  await expect(title).toHaveClass(/moving/);
  expect(await title.locator('span').evaluate((line) => line.getAnimations().length)).toBe(1);
  player.set('TITLE', 'Short one');
  await expect(page.getByTestId('title')).toHaveText('Short one');
  await expect(page.getByTestId('title')).not.toHaveClass(/moving/);
});

test('with no media app open on the PC, the phone offers to open the one that played', async ({ page }) => {
  // The fake source is always open: the state on its way says it is not.
  await page.routeWebSocket(/\/api\/ws/, (socket) => {
    const server = socket.connectToServer();
    server.onMessage((message) => {
      const state = JSON.parse(message.toString()) as { type: string; media: object };
      socket.send(
        JSON.stringify(
          state.type === 'state'
            ? { ...state, media: { ...state.media, source: 'none', title: null }, players: [{ id: 'fake-player', name: 'Fake player' }] }
            : state,
        ),
      );
    });
  });
  await page.reload();
  await expect(page.getByTestId('title')).toHaveText('Nothing playing');
  const open = page.getByTestId('open-players').getByRole('button');
  await expect(open).toHaveText('Open Fake player');
  const answer = page.waitForResponse('**/api/players/open');
  await open.click();
  expect((await answer).status()).toBe(204);
  await expect(open).toHaveText('Opening Fake player…');
  await expect(open).toBeDisabled();
});
