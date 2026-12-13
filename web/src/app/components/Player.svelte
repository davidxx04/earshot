<script lang="ts">
  import { credits as join } from '../../lib/credits';
  import Icon from '../../lib/Icon.svelte';
  import { t } from '../../lib/i18n';
  import { longPress } from '../../lib/longPress';
  import { app } from '../store.svelte';
  import Ear from './Ear.svelte';
  import Progress from './Progress.svelte';
  import Status from './Status.svelte';
  import StreamSheet from './StreamSheet.svelte';

  let sheetOpen = $state(false);

  const media = $derived(app.media);
  const can = $derived(media?.can);
  const title = $derived(media?.title ?? (media?.appName || t('nothingPlaying')));
  const credits = $derived(join(media?.artist, media?.album));
  /** Long titles get smaller type, so that they fit in two lines. */
  const scale = $derived(title.length <= 14 ? 1 : title.length <= 26 ? 0.78 : 0.62);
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
</script>

<!--
  A poster with controls: the cover with square corners, the title wide and hairline thin, and the
  controls in a band of cells split by hairlines. Flat colors that follow the cover; no shadows.
-->
<div class="player">
  <header>
    <button class="settings" aria-label={t('settings')} data-testid="settings" onclick={() => (sheetOpen = true)}>
      <Icon name="settings" size={22} weight={1.2} />
    </button>
    <Status onclick={() => (sheetOpen = true)} />
  </header>

  <div class="art">
    <div class="cover" class:empty={!app.cover} use:longPress={openMenu}>
      {#if app.cover}
        {#key app.cover.url}
          <img src={app.cover.url} alt="" />
        {/key}
      {:else}
        <div class="mark"><Ear /></div>
      {/if}
    </div>
  </div>

  <section>
    {#if notice}
      <p class="notice" role="status">{notice}</p>
    {/if}

    <div class="track" use:longPress={openMenu} data-testid="track-info">
      {#key title}
        <h1 data-testid="title" style:--scale={scale}>{title}</h1>
      {/key}
      <div class="credits">
        <p data-testid="credits">{media?.title ? credits : t('nothingPlayingHint')}</p>
        {#if can?.like}
          <button
            class="like"
            class:on={app.liked}
            aria-label={app.liked ? t('unlike') : t('like')}
            aria-pressed={app.liked}
            data-testid="like"
            onclick={() => app.toggleLike()}
          >
            <Icon name={app.liked ? 'heartFilled' : 'heart'} size={22} weight={1.2} />
          </button>
        {/if}
      </div>
    </div>

    {#if media?.durationSeconds && app.position !== null}
      <Progress position={app.position} duration={media.durationSeconds} seekable={media.can.seek} onseek={(seconds) => app.seek(seconds)} />
    {/if}

    <div class="transport">
      {#if can?.shuffle}
        <button class="cell toggle" class:on={media?.shuffle} aria-label={t('shuffle')} aria-pressed={media?.shuffle ?? false} onclick={() => app.toggleShuffle()}>
          <Icon name="shuffle" size={20} weight={1.2} />
        </button>
      {/if}
      {#if can?.previous}
        <button class="cell" aria-label={t('previous')} onclick={() => app.previous()}><Icon name="skipBack" size={22} weight={1.2} /></button>
      {/if}

      {#if app.listening}
        <button
          class="cell main"
          aria-label={app.playing ? t('pause') : t('play')}
          data-testid="play"
          disabled={media !== null && !can?.playPause}
          onclick={() => app.toggle()}
        >
          <Icon name={app.playing ? 'pause' : 'play'} size={26} />
        </button>
      {:else}
        <button class="cell main listen" data-testid="listen" onclick={() => app.toggle()}>
          <Icon name="headphones" size={22} weight={1.3} />
          <span>{t('listen')}</span>
        </button>
      {/if}

      {#if can?.next}
        <button class="cell" aria-label={t('next')} onclick={() => app.next()}><Icon name="skipForward" size={22} weight={1.2} /></button>
      {/if}
      {#if can?.repeat}
        <button
          class="cell toggle"
          class:on={media?.repeat !== 'none'}
          aria-label={t('repeat')}
          aria-pressed={media?.repeat !== 'none'}
          data-repeat={media?.repeat}
          onclick={() => app.toggleRepeat()}
        >
          <Icon name={media?.repeat === 'one' ? 'repeatOne' : 'repeat'} size={20} weight={1.2} />
        </button>
      {/if}
    </div>

    <nav>
      {#if can?.library}
        <button data-testid="open-lists" onclick={() => app.openLibrary({ kind: 'lists' })}>
          <Icon name="lists" size={18} weight={1.2} />
          <span>{t('lists')}</span>
        </button>
        <button data-testid="open-search" onclick={() => app.openLibrary({ kind: 'search' })}>
          <Icon name="search" size={18} weight={1.2} />
          <span>{t('search')}</span>
        </button>
      {/if}
      <button data-testid="remote" onclick={() => app.openRemote()}>
        <Icon name="window" size={18} weight={1.2} />
        <span>{t('remoteView')}</span>
      </button>
    </nav>

    {#if media && !can?.like}
      <p class="hint" data-testid="like-hint">{t('likeHint')}</p>
    {/if}
  </section>
</div>

<StreamSheet bind:open={sheetOpen} />

<style>
  .player {
    --gutter: 1.25rem;
    height: 100%;
    display: grid;
    grid-template-rows: auto minmax(0, 1fr) auto;
    padding: max(env(safe-area-inset-top), 0.5rem) var(--gutter) max(env(safe-area-inset-bottom), 0.9rem);
    overflow: hidden;
  }

  header {
    display: flex;
    align-items: center;
    justify-content: space-between;
    height: 3.4rem;
  }

  .settings {
    width: 2.75rem;
    height: 2.75rem;
    margin-left: -0.6rem;
    display: grid;
    place-items: center;
    color: var(--muted);
    transition: transform 0.6s cubic-bezier(0.2, 0.8, 0.2, 1);
  }

  .settings:active {
    transform: rotate(60deg);
  }

  /* The cover is as big as the room left allows, and always square. */
  .art {
    min-height: 0;
    container-type: size;
    display: flex;
    align-items: flex-end;
    padding-bottom: 1.4rem;
  }

  .cover {
    width: min(100cqw, 100cqh);
    aspect-ratio: 1;
    background: var(--surface);
  }

  .cover img {
    display: block;
    width: 100%;
    height: 100%;
    object-fit: cover;
    animation: appear 0.9s cubic-bezier(0.2, 0.8, 0.2, 1) both;
  }

  .cover.empty {
    display: grid;
    place-items: center;
    background: none;
    outline: 1px solid var(--line);
    outline-offset: -1px;
  }

  .mark {
    width: 22%;
    opacity: 0.35;
  }

  @keyframes appear {
    from {
      opacity: 0;
      clip-path: inset(0 0 100% 0);
    }
  }

  section {
    display: flex;
    flex-direction: column;
  }

  .notice {
    margin-bottom: 0.9rem;
    padding-left: 0.7rem;
    border-left: 2px solid var(--accent);
    color: var(--accent);
    font: 400 0.7rem/1.5 var(--label);
    letter-spacing: 0.06em;
    text-transform: uppercase;
  }

  h1 {
    font: 160 calc(clamp(2.5rem, 11.5vw, 4.2rem) * var(--scale)) / 0.98 var(--title);
    font-stretch: var(--wide);
    letter-spacing: -0.035em;
    display: -webkit-box;
    -webkit-box-orient: vertical;
    -webkit-line-clamp: 2;
    line-clamp: 2;
    overflow: hidden;
    padding-bottom: 0.08em;
    animation: rise 0.7s cubic-bezier(0.2, 0.8, 0.2, 1) both;
  }

  @keyframes rise {
    from {
      opacity: 0;
      transform: translateY(0.4em);
    }
  }

  .credits {
    display: flex;
    align-items: center;
    gap: 1rem;
    min-height: 2.75rem;
  }

  .credits p {
    flex: 1;
    min-width: 0;
    color: var(--muted);
    font: 400 0.72rem/1.4 var(--label);
    letter-spacing: 0.1em;
    text-transform: uppercase;
    white-space: nowrap;
    overflow: hidden;
    text-overflow: ellipsis;
  }

  .like {
    width: 2.75rem;
    height: 2.75rem;
    margin-right: -0.7rem;
    display: grid;
    place-items: center;
    color: var(--muted);
  }

  .like.on {
    color: var(--accent);
  }

  .like.on :global(svg) {
    animation: pop 0.4s cubic-bezier(0.3, 1.6, 0.5, 1);
  }

  @keyframes pop {
    40% {
      transform: scale(1.3);
    }
  }

  /* A band of cells, like the keys of a machine. */
  .transport {
    display: flex;
    height: 4.6rem;
    margin-top: 0.6rem;
    border-block: 1px solid var(--line);
  }

  .cell {
    flex: 1;
    display: grid;
    place-items: center;
    color: var(--text);
    transition: background-color 0.2s;
  }

  .cell + .cell {
    border-left: 1px solid var(--line);
  }

  .cell:active {
    background: var(--surface);
  }

  .toggle {
    color: var(--muted);
  }

  .cell.on {
    color: var(--accent);
  }

  .main {
    flex: 2.4;
    background: var(--accent);
    color: var(--on-accent);
  }

  .main + .cell {
    border-left-color: transparent;
  }

  .main:active {
    background: color-mix(in oklab, var(--accent) 82%, var(--text));
  }

  .listen {
    display: flex;
    flex-direction: column;
    align-items: center;
    justify-content: center;
    gap: 0.45rem;
    font: 500 0.66rem/1 var(--label);
    letter-spacing: 0.12em;
    text-transform: uppercase;
  }

  nav {
    display: flex;
    border-bottom: 1px solid var(--line);
  }

  nav button {
    flex: 1;
    height: 3.6rem;
    display: flex;
    align-items: center;
    justify-content: center;
    gap: 0.5rem;
    font: 400 0.66rem/1 var(--label);
    letter-spacing: 0.1em;
    text-transform: uppercase;
    white-space: nowrap;
  }

  nav button + button {
    border-left: 1px solid var(--line);
  }

  nav button:active {
    background: var(--surface);
  }

  .hint {
    margin-top: 0.7rem;
    color: var(--muted);
    font: 400 0.64rem/1.5 var(--label);
    letter-spacing: 0.06em;
  }

  /* On its side, the cover goes to the left and the rest to the right. */
  @media (orientation: landscape) and (min-width: 640px) {
    .player {
      grid-template-columns: auto minmax(0, 1fr);
      grid-template-rows: auto minmax(0, 1fr);
      column-gap: 2rem;
      padding-left: max(env(safe-area-inset-left), var(--gutter));
      padding-right: max(env(safe-area-inset-right), var(--gutter));
    }

    header {
      grid-column: 1 / -1;
    }

    .art {
      width: min(46vw, calc(100dvh - 5rem));
      padding-bottom: 0;
    }

    section {
      justify-content: flex-end;
      min-height: 0;
    }

    h1 {
      font-size: calc(clamp(2rem, 9vh, 3.6rem) * var(--scale));
    }

    .transport {
      height: 3.8rem;
    }

    nav button {
      height: 3rem;
    }
  }
</style>
