<script lang="ts">
  import Icon from '../../lib/Icon.svelte';
  import { t, type TextKey } from '../../lib/i18n';
  import { QUALITIES, QUALITY_SETTINGS, resolveQuality, type QualitySetting } from '../../lib/quality';
  import { app } from '../store.svelte';

  let { open = $bindable() }: { open: boolean } = $props();
  let dialog: HTMLDialogElement;

  $effect(() => {
    if (open && !dialog.open) {
      dialog.showModal();
    } else if (!open && dialog.open) {
      dialog.close();
    }
  });

  const names: Record<QualitySetting, [TextKey, TextKey]> = {
    auto: ['qualityAuto', 'qualityAutoHint'],
    max: ['qualityMax', 'qualityMaxHint'],
    high: ['qualityHigh', 'qualityHighHint'],
    saver: ['qualitySaver', 'qualitySaverHint'],
  };

  const perHour = (setting: QualitySetting) => QUALITIES[resolveQuality(setting, app.limited)].megabytesPerHour;

  // With a player on the bridge there is nothing to choose: it is always in charge.
  const sessions = $derived(app.media?.source !== 'bridge' && (app.state?.sessions.length ?? 0) > 1 ? app.state!.sessions : []);
</script>

<dialog
  bind:this={dialog}
  aria-label={t('quality')}
  onclose={() => (open = false)}
  onclick={(event) => {
    if (event.target === dialog) {
      open = false;
    }
  }}
>
  <div class="sheet">
    <h2>{t('quality')}</h2>

    <div class="options" role="radiogroup" aria-label={t('quality')}>
      {#each QUALITY_SETTINGS as setting (setting)}
        <button
          role="radio"
          aria-checked={app.setting === setting}
          class:on={app.setting === setting}
          data-testid="quality-{setting}"
          onclick={() => app.setSetting(setting)}
        >
          <span class="name">{t(names[setting][0])}</span>
          <span class="what">{t(names[setting][1])}</span>
          <span class="data">{t('perHour', perHour(setting))}</span>
        </button>
      {/each}
    </div>

    <dl>
      <div>
        <dt>{t('measured')}</dt>
        <dd data-testid="kbps">{app.kbps === null ? '–' : `${Math.round(app.kbps)} kbps`}</dd>
      </div>
      <div>
        <dt>{t('buffer')}</dt>
        <dd data-testid="buffer">{app.listening ? `${app.bufferSeconds.toFixed(1)} s` : '–'}</dd>
      </div>
      {#if app.state && app.state.connection !== 'unknown'}
        <div class="wide">
          <dt>{t('connection')}</dt>
          <dd data-testid="connection">{app.relayed ? t('connectionRelayed') : t('connectionDirect')}</dd>
        </div>
      {/if}
    </dl>

    {#if app.relayed}
      <p class="note">{t('relayedHint')}</p>
    {/if}

    {#if app.state?.restartPending}
      <p class="note" data-testid="restart-pending">{t('restartPending')}</p>
    {/if}

    {#if sessions.length > 0}
      <h2>{t('source')}</h2>
      <div class="sources" role="radiogroup" aria-label={t('source')}>
        <button role="radio" aria-checked={sessions.every((s) => !s.selected)} onclick={() => app.selectSession(null)}>
          <span>{t('sourceAuto')}</span>
          {#if sessions.every((s) => !s.selected)}<Icon name="check" size={20} />{/if}
        </button>
        {#each sessions as session (session.id)}
          <button role="radio" aria-checked={session.selected} onclick={() => app.selectSession(session.id)}>
            <span>{session.name}</span>
            {#if session.selected}<Icon name="check" size={20} />{/if}
          </button>
        {/each}
      </div>
    {/if}

    {#if app.state?.audio.loopback && app.listening}
      <p class="note">{t('loopback')}</p>
    {/if}

    {#if app.listening}
      <button
        class="stop"
        data-testid="stop"
        onclick={() => {
          app.stopListening();
          open = false;
        }}>{t('stopListening')}</button
      >
    {/if}
  </div>
</dialog>

<style>
  dialog {
    width: 100%;
    max-width: 34rem;
    max-height: 88dvh;
    margin: auto auto 0;
    padding: 0;
    border: 0;
    border-radius: 1.6rem 1.6rem 0 0;
    background: color-mix(in oklab, var(--glow) 70%, var(--background));
    color: var(--text);
    overflow: auto;
  }

  dialog[open] {
    animation: rise 0.28s cubic-bezier(0.2, 0.9, 0.3, 1);
  }

  dialog::backdrop {
    background: rgb(0 0 0 / 0.55);
  }

  @keyframes rise {
    from {
      transform: translateY(40%);
      opacity: 0;
    }
  }

  .sheet {
    display: flex;
    flex-direction: column;
    gap: 1rem;
    padding: 1.4rem 1.25rem max(env(safe-area-inset-bottom), 1.4rem);
  }

  h2 {
    font: 800 1.7rem/1 var(--title);
  }

  .options {
    display: grid;
    gap: 0.4rem;
  }

  .options button {
    display: grid;
    grid-template: 'name data' auto 'what data' auto / 1fr auto;
    align-items: center;
    padding: 0.75rem 1rem;
    border-radius: 1rem;
    background: var(--surface);
    text-align: left;
  }

  .options .on {
    background: var(--accent);
    color: var(--on-accent);
  }

  .name {
    grid-area: name;
    font-weight: 700;
  }

  .what {
    grid-area: what;
    font-size: 0.85rem;
    opacity: 0.75;
  }

  .data {
    grid-area: data;
    font: 400 0.75rem var(--readout);
  }

  dl {
    display: grid;
    grid-template-columns: 1fr 1fr;
    gap: 0.4rem;
    margin: 0;
  }

  dl div {
    padding: 0.7rem 1rem;
    border: 1px solid var(--line);
    border-radius: 1rem;
  }

  dl .wide {
    grid-column: 1 / -1;
    display: flex;
    align-items: center;
    justify-content: space-between;
  }

  dt {
    color: var(--muted);
    font-size: 0.82rem;
  }

  dd {
    margin: 0.15rem 0 0;
    font: 500 1.05rem var(--readout);
  }

  .sources button {
    width: 100%;
    display: flex;
    align-items: center;
    justify-content: space-between;
    min-height: 3rem;
    border-bottom: 1px solid var(--line);
    text-align: left;
  }

  .note {
    color: var(--muted);
    font-size: 0.88rem;
  }

  .stop {
    min-height: 3.2rem;
    border-radius: 1rem;
    border: 1px solid var(--line);
    font-weight: 600;
  }
</style>
