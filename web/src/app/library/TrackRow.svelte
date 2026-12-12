<script lang="ts">
  import { credits as join } from '../../lib/credits';
  import Icon from '../../lib/Icon.svelte';
  import { t } from '../../lib/i18n';
  import { longPress } from '../../lib/longPress';
  import type { LibraryTrack } from '../../lib/types';
  import Picture from './Picture.svelte';

  let {
    track,
    current = false,
    onplay,
    onlike,
    onqueue,
    onmenu,
  }: {
    track: LibraryTrack;
    current?: boolean;
    onplay: () => void;
    onlike: () => void;
    onqueue: () => void;
    /** A long press: the menu of the song. */
    onmenu?: () => void;
  } = $props();

  const credits = $derived(join(track.artist, track.album));
</script>

<li class="row" class:current data-testid="track">
  <button class="song" onclick={onplay} use:longPress={onmenu} aria-label="{t('play')}: {track.title}">
    <Picture image={track.image} size={2.9} />
    <span class="text">
      <span class="title">{track.title}</span>
      {#if credits}<span class="credits">{credits}</span>{/if}
    </span>
  </button>
  {#if track.liked !== null}
    <button
      class="action like"
      class:on={track.liked}
      aria-label={track.liked ? t('unlike') : t('like')}
      aria-pressed={track.liked}
      data-testid="track-like"
      onclick={onlike}
    >
      <Icon name={track.liked ? 'heartFilled' : 'heart'} size={24} />
    </button>
  {/if}
  <button class="action" aria-label={t('addToQueue')} data-testid="track-queue" onclick={onqueue}>
    <Icon name="queue" size={24} />
  </button>
</li>

<style>
  .row {
    display: flex;
    align-items: center;
    gap: 0.15rem;
    padding-right: 0.25rem;
    border-radius: 0.9rem;
  }

  .song {
    flex: 1;
    min-width: 0;
    display: flex;
    align-items: center;
    gap: 0.8rem;
    padding: 0.4rem 0.5rem;
    border-radius: 0.9rem;
    text-align: left;
  }

  .song:active {
    background: var(--surface);
  }

  .text {
    min-width: 0;
    display: flex;
    flex-direction: column;
    gap: 0.15rem;
  }

  .title,
  .credits {
    white-space: nowrap;
    overflow: hidden;
    text-overflow: ellipsis;
  }

  .title {
    font-weight: 600;
  }

  .current .title {
    color: var(--accent);
  }

  .credits {
    color: var(--muted);
    font-size: 0.88rem;
  }

  .action {
    width: 2.9rem;
    height: 2.9rem;
    flex: none;
    display: grid;
    place-items: center;
    border-radius: 0.9rem;
    color: var(--muted);
  }

  .action:active {
    background: var(--surface);
    transform: scale(0.93);
  }

  .like.on {
    color: var(--accent);
  }
</style>
