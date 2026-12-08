import { FakePlayer } from './fakePlayer';
import { expect, test } from './host';

test.use({ hostSettings: { args: ['--test-source', 'silence'], bridge: true } });

let player: FakePlayer;

test.beforeEach(async ({ page, host }) => {
  player = await FakePlayer.connect(host.bridgePort, { library: true });
  await host.open(page);
  await expect(page.getByTestId('title')).toHaveText('Paper Lanterns');
});

test.afterEach(() => player.close());

const lastAsk = () => player.asks.at(-1)!;

test('a list shows its songs and plays all of them', async ({ page }) => {
  await page.getByTestId('open-lists').click();
  await expect(page.getByTestId('list')).toHaveText([/Liked songs/, /Road Trip\s*3 songs/, /Long one/]);

  await page.getByTestId('list').filter({ hasText: 'Road Trip' }).click();
  await expect(page.getByTestId('library').getByRole('heading')).toHaveText('Road Trip');
  await expect(page.getByTestId('track')).toHaveCount(3);
  // The song that sounds now is marked.
  await expect(page.getByTestId('track').first()).toHaveClass(/current/);

  await page.getByTestId('play-all').click();
  await expect.poll(lastAsk).toMatchObject({ op: 'play', list: 'list:1', track: null });
});

test('a tap on a song plays it inside its list, and the phone starts listening', async ({ page }) => {
  await page.getByTestId('open-lists').click();
  await page.getByTestId('list').filter({ hasText: 'Road Trip' }).click();
  await page.getByLabel('Play: Copper Moon').click();
  await expect.poll(lastAsk).toMatchObject({ op: 'play', list: 'list:1', track: 'track:3' });
  await expect(page.getByTestId('track').nth(2)).toHaveClass(/current/);
  // A toggle after the play would have paused it again.
  await page.waitForTimeout(1500);
  expect(player.orders).not.toContain('TOGGLE_PLAYING');
  expect(player.state.STATE).toBe('PLAYING');

  await page.goBack();
  await page.goBack();
  await expect(page.getByTestId('library')).toBeHidden();
  await expect(page.getByTestId('title')).toHaveText('Copper Moon');
  await expect(page.getByTestId('play')).toBeVisible(); // listening
});

test('each song can be liked and queued', async ({ page }) => {
  await page.getByTestId('open-lists').click();
  await page.getByTestId('list').filter({ hasText: 'Road Trip' }).click();
  const first = page.getByTestId('track').first();
  const like = first.getByTestId('track-like');

  await expect(like).toHaveAttribute('aria-pressed', 'false');
  await like.click();
  await expect(like).toHaveAttribute('aria-pressed', 'true');
  await expect.poll(() => player.liked.has('track:1')).toBe(true);
  await like.click();
  await expect.poll(() => player.liked.has('track:1')).toBe(false);
  await expect(like).toHaveAttribute('aria-pressed', 'false');

  await first.getByTestId('track-queue').click();
  await expect(page.getByTestId('toast')).toHaveText('Added to the queue');
  expect(player.queued).toEqual(['track:1']);
});

test('search finds songs and plays one alone', async ({ page }) => {
  await page.getByTestId('open-search').click();
  await expect(page.getByTestId('search-input')).toBeFocused();
  await page.getByTestId('search-input').fill('salt');
  await expect(page.getByTestId('track')).toHaveText([/Salt on the Window/]);
  await expect(page.getByTestId('track-like')).toHaveAttribute('aria-pressed', 'true');

  await page.getByTestId('track').getByRole('button', { name: /Salt on the Window/ }).click();
  await expect.poll(lastAsk).toMatchObject({ op: 'play', list: null, track: 'track:2' });

  await page.getByTestId('search-input').fill('nothing like this');
  await expect(page.getByText('Nothing found')).toBeVisible();
});

test('long lists arrive page by page while scrolling', async ({ page }) => {
  await page.getByTestId('open-lists').click();
  await page.getByTestId('list').filter({ hasText: 'Long one' }).click();
  await expect(page.getByTestId('track')).toHaveCount(100);

  await page.getByTestId('track').last().scrollIntoViewIfNeeded();
  await expect(page.getByTestId('track')).toHaveCount(200);
  await page.getByTestId('track').last().scrollIntoViewIfNeeded();
  await expect(page.getByTestId('track')).toHaveCount(250);
  await expect(page.getByTestId('track').last()).toContainText('Song number 250');
});

test('the back button goes back one screen', async ({ page }) => {
  await page.getByTestId('open-lists').click();
  await page.getByTestId('list').filter({ hasText: 'Road Trip' }).click();
  await page.goBack();
  await expect(page.getByTestId('library').getByRole('heading')).toHaveText('Playlists');
  await page.getByLabel('Back').click();
  await expect(page.getByTestId('library')).toBeHidden();
});

test('says so when the player is gone', async ({ page }) => {
  await page.getByTestId('open-lists').click();
  await expect(page.getByTestId('list')).toHaveCount(3);
  player.close();
  await page.getByLabel('Back').click();
  await expect(page.getByTestId('open-lists')).toBeHidden();
});

test('without the extension there are no buttons', async ({ page, host }) => {
  player.close();
  const plain = await FakePlayer.connect(host.bridgePort);
  try {
    await expect(page.getByTestId('title')).toHaveText('Paper Lanterns');
    await expect(page.getByTestId('open-lists')).toBeHidden();
    await expect(page.getByTestId('open-search')).toBeHidden();
  } finally {
    plain.close();
  }
});
