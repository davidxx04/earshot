<script lang="ts">
  import Icon from '../../lib/Icon.svelte';
  import { t } from '../../lib/i18n';
  import { app } from '../store.svelte';
  import Ear from './Ear.svelte';
  import Progress from './Progress.svelte';
  import Status from './Status.svelte';
  import StreamSheet from './StreamSheet.svelte';

  let sheetOpen = $state(false);

  const media = $derived(app.media);
  const can = $derived(media?.can);
  const credits = $derived([media?.artist, media?.album].filter(Boolean).join(' · '));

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

<div class="player">
  <div class="cover" class:empty={!app.cover}>
    {#if app.cover}
      {#key app.cover.url}
        <img src={app.cover.url} alt="" />
      {/key}
    {:else}
      <div class="mark"><Ear /></div>
    {/if}
  </div>

  <header>
    <span class="host">{app.state?.hostName ?? ''}</span>
    <Status onclick={() => (sheetOpen = true)} />
  </header>

  <section>
    {#if notice}
      <p class="notice" role="status">{notice}</p>
    {/if}

    <div class="track">
      <h1 data-testid="title">{media?.title ?? (media?.appName || t('nothingPlaying'))}</h1>
      <p data-testid="credits">{media?.title ? credits : t('nothingPlayingHint')}</p>
    </div>

    {#if media?.durationSeconds && app.position !== null}
      <Progress position={app.position} duration={media.durationSeconds} seekable={media.can.seek} onseek={(seconds) => app.seek(seconds)} />
    {/if}

    <div class="transport">
      {#if can?.previous}
        <button class="step" aria-label={t('previous')} onclick={() => app.previous()}><Icon name="previous" size={34} /></button>
      {/if}

      {#if app.listening}
        <button
          class="main"
          class:playing={app.playing}
          aria-label={app.playing ? t('pause') : t('play')}
          data-testid="play"
          disabled={media !== null && !can?.playPause}
          onclick={() => app.toggle()}
        >
          <Icon name={app.playing ? 'pause' : 'play'} size={38} />
        </button>
      {:else}
        <button class="main wide" data-testid="listen" onclick={() => app.toggle()}>
          <Icon name="headphones" size={30} />
          <span>{t('listen')}</span>
        </button>
      {/if}

      {#if can?.next}
        <button class="step" aria-label={t('next')} onclick={() => app.next()}><Icon name="next" size={34} /></button>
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
          <Icon name={app.liked ? 'heartFilled' : 'heart'} size={36} />
        </button>
      {/if}
    </div>

    {#if can?.library}
      <div class="library">
        <button class="small labelled" data-testid="open-lists" onclick={() => app.openLibrary({ kind: 'lists' })}>
          <Icon name="lists" />
          <span>{t('lists')}</span>
        </button>
        <button class="small labelled" data-testid="open-search" onclick={() => app.openLibrary({ kind: 'search' })}>
          <Icon name="search" />
          <span>{t('search')}</span>
        </button>
      </div>
    {/if}

    <div class="extras">
      {#if can?.shuffle}
        <button class="small" class:on={media?.shuffle} aria-label={t('shuffle')} aria-pressed={media?.shuffle ?? false} onclick={() => app.toggleShuffle()}>
          <Icon name="shuffle" />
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
          <Icon name={media?.repeat === 'one' ? 'repeatOne' : 'repeat'} />
        </button>
      {/if}
      {#if can?.volume}
        <label class="volume">
          <Icon name="volume" size={20} />
          <input
            type="range"
            min="0"
            max="100"
            value={media?.volume ?? 0}
            aria-label={t('volume')}
            style:--fill="{media?.volume ?? 0}%"
            onchange={(event) => app.setVolume(event.currentTarget.valueAsNumber)}
          />
        </label>
      {:else}
        <span class="spacer"></span>
      {/if}
      <button class="small labelled" data-testid="remote" onclick={() => app.openRemote()}>
        <Icon name="window" />
        <span>{t('remoteView')}</span>
      </button>
    </div>

    {#if media && !can?.like}
      <p class="hint" data-testid="like-hint">{t('likeHint')}</p>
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
    padding: max(env(safe-area-inset-top), 0.75rem) 1.25rem max(env(safe-area-inset-bottom), 1.25rem);
    overflow: hidden;
  }

  /* The cover fills the top of the screen and melts into the background. */
  .cover {
    position: absolute;
    inset: 0 0 auto;
    height: min(100vw, 58dvh);
    mask-image: linear-gradient(to bottom, #000 52%, transparent);
  }

  .cover::after {
    content: '';
    position: absolute;
    inset: 0 0 auto;
    height: 7rem;
    background: linear-gradient(to bottom, rgb(0 0 0 / 0.55), transparent);
  }

  .cover img {
    width: 100%;
    height: 100%;
    object-fit: cover;
    animation: appear 0.7s ease both;
  }

  .cover.empty {
    display: grid;
    place-items: center;
  }

  .mark {
    width: min(42vw, 13rem);
    opacity: 0.5;
  }

  @keyframes appear {
    from {
      opacity: 0;
      transform: scale(1.04);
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
    gap: 1rem;
  }

  .host {
    font: 500 0.72rem var(--readout);
    letter-spacing: 0.02em;
    text-shadow: 0 1px 6px rgb(0 0 0 / 0.6);
    overflow: hidden;
    text-overflow: ellipsis;
    white-space: nowrap;
  }

  section {
    display: flex;
    flex-direction: column;
    gap: 1.1rem;
  }

  .notice {
    align-self: flex-start;
    padding: 0.4rem 0.8rem;
    border-radius: 0.6rem;
    background: color-mix(in oklab, var(--background) 72%, transparent);
    backdrop-filter: blur(12px);
    font-size: 0.9rem;
  }

  .track h1 {
    font: 800 clamp(2.5rem, 13vw, 3.9rem) / 0.98 var(--title);
    letter-spacing: -0.005em;
    text-wrap: balance;
    display: -webkit-box;
    -webkit-box-orient: vertical;
    -webkit-line-clamp: 2;
    line-clamp: 2;
    overflow: hidden;
  }

  .track p {
    margin-top: 0.3rem;
    color: var(--muted);
    font-size: 1.05rem;
    white-space: nowrap;
    overflow: hidden;
    text-overflow: ellipsis;
  }

  .transport {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 0.4rem;
  }

  .step {
    width: 4.1rem;
    height: 4.1rem;
    display: grid;
    place-items: center;
    border-radius: 1.4rem;
    transition:
      transform 0.12s,
      background 0.2s;
  }

  .step:active,
  .main:active {
    transform: scale(0.93);
  }

  .step:active {
    background: var(--surface);
  }

  .main {
    width: 5.6rem;
    height: 5.6rem;
    display: grid;
    place-items: center;
    border-radius: 1.9rem;
    background: var(--accent);
    color: var(--on-accent);
    transition:
      transform 0.12s,
      border-radius 0.35s cubic-bezier(0.3, 1.4, 0.5, 1);
  }

  .main.playing {
    border-radius: 2.8rem;
  }

  .main.wide {
    width: auto;
    flex: 1;
    max-width: 14rem;
    display: flex;
    align-items: center;
    justify-content: center;
    gap: 0.6rem;
    padding: 0 0.6rem;
    font: 750 1.55rem/1 var(--title);
    letter-spacing: 0.01em;
    white-space: nowrap;
  }

  .like.on {
    color: var(--accent);
  }

  .like.on :global(svg) {
    animation: pop 0.35s cubic-bezier(0.3, 1.6, 0.5, 1);
  }

  @keyframes pop {
    40% {
      transform: scale(1.28);
    }
  }

  .extras {
    display: flex;
    align-items: center;
    gap: 0.35rem;
    min-height: 3rem;
  }

  .spacer {
    flex: 1;
  }

  .library {
    display: flex;
    gap: 0.6rem;
  }

  .library .small {
    flex: 1;
    height: 3.2rem;
    font-size: 1rem;
  }

  .small {
    min-width: 3rem;
    height: 3rem;
    display: flex;
    align-items: center;
    justify-content: center;
    gap: 0.5rem;
    border-radius: 1rem;
    color: var(--muted);
  }

  .small.on {
    color: var(--accent);
  }

  .small.labelled {
    padding: 0 0.95rem;
    background: var(--surface);
    color: var(--text);
    font-size: 0.95rem;
    font-weight: 550;
  }

  .volume {
    flex: 1;
    min-width: 0;
    display: flex;
    align-items: center;
    gap: 0.5rem;
    color: var(--muted);
    padding: 0 0.4rem;
  }

  .hint {
    color: var(--muted);
    font-size: 0.82rem;
    text-align: center;
  }

  input[type='range'] {
    appearance: none;
    width: 100%;
    min-width: 0;
    height: 2rem;
    margin: 0;
    background: none;
  }

  input[type='range']::-webkit-slider-runnable-track {
    height: 4px;
    border-radius: 2px;
    background: linear-gradient(to right, var(--text) var(--fill), var(--line) var(--fill));
  }

  input[type='range']::-webkit-slider-thumb {
    appearance: none;
    width: 14px;
    height: 14px;
    margin-top: -5px;
    border-radius: 50%;
    background: var(--text);
  }

  /* On its side, the cover goes to the left and the controls to the right. */
  @media (orientation: landscape) and (min-width: 640px) {
    .player {
      padding-left: calc(min(50vw, 100dvh) + 2rem);
      padding-right: max(env(safe-area-inset-right), 2rem);
    }

    .cover {
      inset: 0 auto 0 0;
      width: min(50vw, 100dvh);
      height: 100%;
      mask-image: linear-gradient(to right, #000 78%, transparent);
    }

    .track h1 {
      font-size: clamp(2.2rem, 11vh, 4.6rem);
    }

    section {
      gap: clamp(0.4rem, 2.4vh, 1.1rem);
    }
  }
</style>
