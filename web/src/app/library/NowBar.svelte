<script lang="ts">
  import { credits } from '../../lib/credits';
  import Icon from '../../lib/Icon.svelte';
  import { t } from '../../lib/i18n';
  import { app } from '../store.svelte';
  import Picture from './Picture.svelte';

  // What sounds, at the bottom of the library: a tap goes back to the player. Plain colors and no blur, for slow phones.
  const media = $derived(app.media);
</script>

{#if media?.title}
  <div class="bar" data-testid="now-bar">
    <button class="open" aria-label={t('backToPlayer')} onclick={() => app.leaveLibrary()}>
      <Picture src={app.cover?.url} size={2.6} />
      <span class="text">
        <span class="title">{media.title}</span>
        <span class="credits">{credits(media.artist, media.album)}</span>
      </span>
    </button>
    {#if app.listening && media.can.playPause}
      <button class="toggle" aria-label={app.playing ? t('pause') : t('play')} data-testid="now-toggle" onclick={() => app.toggle()}>
        <Icon name={app.playing ? 'pause' : 'play'} size={26} />
      </button>
    {/if}
  </div>
{/if}

<style>
  .bar {
    flex: none;
    display: flex;
    align-items: center;
    gap: 0.25rem;
    padding: 0.5rem 0.6rem max(env(safe-area-inset-bottom), 0.5rem) 1.25rem;
    border-top: 1px solid var(--line);
    background: var(--sheet);
  }

  .open {
    flex: 1;
    min-width: 0;
    display: flex;
    align-items: center;
    gap: 0.75rem;
    text-align: left;
  }

  .text {
    min-width: 0;
    display: flex;
    flex-direction: column;
  }

  .title,
  .credits {
    white-space: nowrap;
    overflow: hidden;
    text-overflow: ellipsis;
  }

  .title {
    font: 300 1rem/1.3 var(--title);
    font-stretch: 125%;
  }

  .credits {
    color: var(--muted);
    font: 400 0.64rem/1.5 var(--label);
    letter-spacing: 0.08em;
    text-transform: uppercase;
  }

  .toggle {
    width: 2.9rem;
    height: 2.9rem;
    flex: none;
    display: grid;
    place-items: center;
  }

  .toggle:active {
    background: var(--surface);
  }
</style>
