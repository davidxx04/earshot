<script lang="ts">
  import { openPlayer } from '../../lib/api';
  import { credits as join } from '../../lib/credits';
  import { EXTENSION_PAGE } from '../../lib/extension';
  import Icon from '../../lib/Icon.svelte';
  import Logo from '../../lib/Logo.svelte';
  import { t } from '../../lib/i18n';
  import { longPress } from '../../lib/longPress';
  import { marquee } from '../../lib/marquee';
  import type { PlayerApp } from '../../lib/types';
  import { app } from '../store.svelte';
  import Progress from './Progress.svelte';
  import Status from './Status.svelte';
  import StreamSheet from './StreamSheet.svelte';

  let sheetOpen = $state(false);
  /** The app being opened on the PC. */
  let opening = $state<string | null>(null);

  const media = $derived(app.media);
  const can = $derived(media?.can);
  const title = $derived(media?.title ?? (media?.appName || t('nothingPlaying')));
  const credits = $derived(join(media?.artist, media?.album));
  /** Long titles get smaller type, so that they fit in two lines. */
  const scale = $derived(title.length <= 14 ? 1 : title.length <= 26 ? 0.8 : 0.64);
  /** Hidden under another screen, the title has no need to move. */
  const covered = $derived(app.library !== null || app.remoteOpen);
  /** With nothing open on the PC, the apps that have played there, to open one. */
  const players = $derived(media ? [] : (app.state?.players ?? []));
  /** A long press on the song opens its menu, if the player can tell which song it is. */
  const openMenu = $derived(can?.library && media?.title ? () => app.openSongMenu(null) : undefined);

  const notice = $derived.by(() => {
    if (app.state?.audio.error && app.listening) {
      return t('audioProblem', app.state.audio.error);
    }
    if (app.state?.audio.streamingPaused) {
      return t('streamingPaused');
    }
    if (app.lostConnection) {
      return t('pausedByConnection');
    }
    if (app.updatedTo) {
      return t('updated', app.updatedTo);
    }
    return null;
  });

  async function open(player: PlayerApp) {
    opening = player.id;
    if (!(await openPlayer(player.id))) {
      opening = null;
      app.showToast(t('openPlayerFailed', player.name));
      return;
    }
    // It takes a few seconds to start. Once it is open, these buttons go away by themselves.
    setTimeout(() => {
      if (opening === player.id) {
        opening = null;
      }
    }, 20_000);
  }
</script>

<!-- The cover fills the top and melts into the colors it gives; the type is wide and thin, the controls have room. -->
<div class="player">
  <div class="cover" class:empty={!app.cover} use:longPress={openMenu}>
    {#if app.cover}
      {#key app.cover.url}
        <img src={app.cover.url} alt="" />
      {/key}
    {:else}
      <div class="mark"><Logo /></div>
    {/if}
  </div>

  <header>
    <button class="settings" aria-label={t('settings')} data-testid="settings" onclick={() => (sheetOpen = true)}>
      <Icon name="settings" size={22} weight={1.3} />
    </button>
    <Status onclick={() => (sheetOpen = true)} />
  </header>

  <section>
    {#if app.unreachable}
      <button class="notice warning" data-testid="unreachable" onclick={() => app.openHelp()}>
        <span>{t('unreachable')}</span>
        <strong>{t('howToFix')} →</strong>
      </button>
    {:else if notice}
      <p class="notice" role="status">{notice}</p>
    {/if}

    <div class="track" use:longPress={openMenu} data-testid="track-info">
      {#key title}
        <h1 data-testid="title" style:--scale={scale} use:marquee={{ text: title, paused: covered }}><span>{title}</span></h1>
      {/key}
      {#if media?.title}
        <p data-testid="credits" use:marquee={{ text: credits, paused: covered }}><span>{credits}</span></p>
      {:else}
        <p class="hint-line" data-testid="credits">{t('nothingPlayingHint')}</p>
      {/if}
    </div>

    {#if media?.durationSeconds && app.position !== null}
      <Progress position={app.position} duration={media.durationSeconds} seekable={media.can.seek} onseek={(seconds) => app.seek(seconds)} />
    {/if}

    <div class="transport">
      {#if can?.previous}
        <button class="step" aria-label={t('previous')} onclick={() => app.previous()}><Icon name="skipBack" size={30} weight={1.3} /></button>
      {/if}

      {#if app.listening}
        <button
          class="main"
          aria-label={app.playing ? t('pause') : t('play')}
          data-testid="play"
          disabled={media !== null && !can?.playPause}
          onclick={() => app.toggle()}
        >
          <Icon name={app.playing ? 'pause' : 'play'} size={32} />
        </button>
      {:else}
        <button class="main wide" data-testid="listen" onclick={() => app.toggle()}>
          <Icon name="headphones" size={24} weight={1.5} />
          <span>{t('listen')}</span>
        </button>
      {/if}

      {#if can?.next}
        <button class="step" aria-label={t('next')} onclick={() => app.next()}><Icon name="skipForward" size={30} weight={1.3} /></button>
      {/if}

      {#if can?.like}
        <button
          class="step like"
          class:on={app.liked}
          aria-label={app.liked ? t('unlike') : t('like')}
          aria-pressed={app.liked}
          data-testid="like"
          onclick={() => app.toggleLike()}
        >
          <Icon name={app.liked ? 'heartFilled' : 'heart'} size={28} weight={1.3} />
        </button>
      {/if}
    </div>

    {#if can?.library}
      <div class="more">
        <button class="pill" data-testid="open-lists" onclick={() => app.openLibrary({ kind: 'lists' })}>
          <Icon name="lists" size={20} />
          <span>{t('lists')}</span>
        </button>
        <button class="pill" data-testid="open-search" onclick={() => app.openLibrary({ kind: 'search' })}>
          <Icon name="search" size={20} />
          <span>{t('search')}</span>
        </button>
      </div>
    {/if}

    {#if players.length > 0}
      <div class="more players" data-testid="open-players">
        {#each players as player (player.id)}
          <button class="pill" disabled={opening !== null} onclick={() => open(player)}>
            <Icon name="open" size={20} />
            <span>{t(opening === player.id ? 'openingPlayer' : 'openPlayer', player.name)}</span>
          </button>
        {/each}
      </div>
    {/if}

    <div class="extras">
      {#if can?.shuffle}
        <button class="small" class:on={media?.shuffle} aria-label={t('shuffle')} aria-pressed={media?.shuffle ?? false} onclick={() => app.toggleShuffle()}>
          <Icon name="shuffle" size={22} weight={1.3} />
        </button>
      {/if}
      {#if can?.repeat}
        <button
          class="small"
          class:on={media?.repeat !== 'none'}
          aria-label={t('repeat')}
          aria-pressed={media?.repeat !== 'none'}
          data-repeat={media?.repeat}
          onclick={() => app.toggleRepeat()}
        >
          <Icon name={media?.repeat === 'one' ? 'repeatOne' : 'repeat'} size={22} weight={1.3} />
        </button>
      {/if}
      <span class="spacer"></span>
      <button class="pill quiet" data-testid="remote" onclick={() => app.openRemote()}>
        <Icon name="window" size={20} />
        <span>{t('remoteView')}</span>
      </button>
    </div>

    {#if media && !can?.library && !app.state?.playerExtension}
      <p class="hint" data-testid="extension-hint">
        {t('extensionHint')}
        <a href={EXTENSION_PAGE} target="_blank" rel="noreferrer">{t('extensionHow')}</a>
      </p>
    {/if}
  </section>
</div>

<StreamSheet bind:open={sheetOpen} />

<style>
  .player {
    position: relative;
    height: 100%;
    display: flex;
    flex-direction: column;
    justify-content: space-between;
    padding: max(env(safe-area-inset-top), 0.75rem) 1.4rem max(env(safe-area-inset-bottom), 1.1rem);
    overflow: hidden;
  }

  /* From the very top, a little under half of the screen, fading into the background. */
  .cover {
    position: absolute;
    inset: 0 0 auto;
    height: min(100vw, 48dvh);
    mask-image: linear-gradient(to bottom, #000 50%, transparent);
  }

  .cover::after {
    content: '';
    position: absolute;
    inset: 0 0 auto;
    height: 6.5rem;
    background: linear-gradient(to bottom, rgb(0 0 0 / 0.5), transparent);
  }

  .cover img {
    width: 100%;
    height: 100%;
    object-fit: cover;
    animation: appear 0.9s cubic-bezier(0.2, 0.8, 0.2, 1) both;
  }

  /* Without a cover, the logo whole: nothing fades it and no shade darkens it. */
  .cover.empty {
    display: grid;
    place-items: center;
    mask-image: none;
  }

  .cover.empty::after {
    display: none;
  }

  .mark {
    width: min(30vw, 8.5rem);
  }

  @keyframes appear {
    from {
      opacity: 0;
      transform: scale(1.05);
    }
  }

  header,
  section {
    position: relative;
  }

  header {
    display: flex;
    align-items: center;
    justify-content: space-between;
  }

  .settings {
    width: 2.6rem;
    height: 2.6rem;
    display: grid;
    place-items: center;
    border-radius: 50%;
    background: color-mix(in oklab, var(--background) 45%, transparent);
    transition: transform 0.6s cubic-bezier(0.2, 0.8, 0.2, 1);
  }

  .settings:active {
    transform: rotate(60deg);
  }

  section {
    display: flex;
    flex-direction: column;
    gap: 1.4rem;
  }

  .notice {
    align-self: flex-start;
    padding: 0.55rem 0.9rem;
    border-radius: 1rem;
    background: color-mix(in oklab, var(--background) 70%, transparent);
    font-size: 0.9rem;
  }

  .warning {
    display: flex;
    flex-direction: column;
    align-items: flex-start;
    gap: 0.15rem;
    text-align: left;
    border: 1px solid color-mix(in oklab, #ffd27a 45%, transparent);
    background: color-mix(in oklab, #ffd27a 14%, var(--background));
  }

  .warning strong {
    color: #ffd27a;
    font-weight: 350;
  }

  h1 {
    font: 330 calc(clamp(2.4rem, 11vw, 4rem) * var(--scale)) / 1 var(--title);
    font-stretch: var(--wide);
    letter-spacing: -0.035em;
    display: -webkit-box;
    -webkit-box-orient: vertical;
    -webkit-line-clamp: 2;
    line-clamp: 2;
    overflow: hidden;
    padding-bottom: 0.06em;
    animation: rise 0.7s cubic-bezier(0.2, 0.8, 0.2, 1) both;
  }

  /* A title too long for two lines, and credits too long for one, go on one line that slides (see marquee.ts). The edges fade
     in the padding, so the text still starts where the rest does. */
  h1:global(.moving),
  .track p:global(.moving) {
    display: block;
    white-space: nowrap;
    text-overflow: clip;
    padding-inline: 0.7rem;
    margin-inline: -0.7rem;
    mask-image: linear-gradient(to right, transparent, #000 0.7rem, #000 calc(100% - 0.7rem), transparent);
  }

  h1:global(.moving) > span,
  .track p:global(.moving) > span {
    display: inline-block;
  }

  @keyframes rise {
    from {
      opacity: 0;
      transform: translateY(0.35em);
    }
  }

  .track p {
    margin-top: 0.45rem;
    color: var(--muted);
    font-size: 1.02rem;
    white-space: nowrap;
    overflow: hidden;
    text-overflow: ellipsis;
  }

  .track p.hint-line {
    white-space: normal;
  }

  .transport {
    display: flex;
    align-items: center;
    justify-content: space-between;
  }

  .step {
    width: 3.6rem;
    height: 3.6rem;
    display: grid;
    place-items: center;
    border-radius: 50%;
    transition: background-color 0.2s;
  }

  .step:active,
  .small:active {
    background: var(--surface);
  }

  .main {
    width: 5rem;
    height: 5rem;
    display: grid;
    place-items: center;
    border-radius: 50%;
    background: var(--accent);
    color: var(--on-accent);
    transition: transform 0.15s;
  }

  .main:active {
    transform: scale(0.94);
  }

  .main.wide {
    width: auto;
    padding: 0 1.6rem;
    border-radius: 2.5rem;
    display: flex;
    align-items: center;
    gap: 0.6rem;
    font: 350 1.08rem/1 var(--body);
    font-stretch: var(--text-width);
    white-space: nowrap;
  }

  .like.on,
  .small.on {
    color: var(--highlight);
  }

  .like.on :global(svg) {
    animation: pop 0.4s cubic-bezier(0.3, 1.6, 0.5, 1);
  }

  @keyframes pop {
    40% {
      transform: scale(1.3);
    }
  }

  .more {
    display: flex;
    gap: 0.7rem;
  }

  .players {
    flex-wrap: wrap;
  }

  .players .pill {
    flex: 1 1 auto;
    padding-inline: 1.2rem;
  }

  .pill {
    flex: 1;
    height: 3.3rem;
    display: flex;
    align-items: center;
    justify-content: center;
    gap: 0.55rem;
    border-radius: 1.65rem;
    background: var(--surface);
    font-size: 0.98rem;
    font-weight: 350;
    white-space: nowrap;
  }

  .pill:active {
    background: color-mix(in oklab, var(--text) 14%, transparent);
  }

  .extras {
    display: flex;
    align-items: center;
    gap: 0.4rem;
    margin-top: -0.4rem;
  }

  .small {
    width: 2.9rem;
    height: 2.9rem;
    display: grid;
    place-items: center;
    border-radius: 50%;
    color: var(--muted);
  }

  .spacer {
    flex: 1;
  }

  .pill.quiet {
    flex: none;
    height: 2.9rem;
    padding: 0 1.1rem;
    background: none;
    border: 1px solid var(--line);
    font-size: 0.92rem;
  }

  .hint {
    color: var(--muted);
    font-size: 0.82rem;
  }

  .hint a {
    color: var(--text);
    text-decoration: underline;
    text-underline-offset: 0.15em;
    white-space: nowrap;
  }

  /* On its side, the cover goes to the left and the controls to the right. */
  @media (orientation: landscape) and (min-width: 640px) {
    .player {
      padding-left: calc(min(46vw, 100dvh) + 2rem);
      padding-right: max(env(safe-area-inset-right), 2rem);
    }

    .cover {
      inset: 0 auto 0 0;
      width: min(46vw, 100dvh);
      height: 100%;
      mask-image: linear-gradient(to right, #000 75%, transparent);
    }

    h1 {
      font-size: calc(clamp(2rem, 9vh, 3.4rem) * var(--scale));
    }

    section {
      gap: clamp(0.5rem, 2.6vh, 1.2rem);
    }
  }
</style>
