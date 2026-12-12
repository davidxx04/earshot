<script lang="ts">
  import { t } from '../../lib/i18n';
  import { app } from '../store.svelte';

  let { onclick }: { onclick: () => void } = $props();

  const kind = $derived.by(() => {
    if (!app.online) {
      return 'offline';
    }
    switch (app.engineStatus) {
      case 'idle':
        return 'idle';
      case 'playing':
        return 'live';
      case 'connecting':
        return 'connecting';
      case 'reconnecting':
        return 'reconnecting';
    }
  });

  const label = $derived(
    { offline: t('statusOffline'), idle: t('statusIdle'), live: t('statusLive'), connecting: t('statusConnecting'), reconnecting: t('statusReconnecting') }[
      kind
    ],
  );
</script>

<!-- The whole label takes the color of the state: green live, amber on the way, red without connection. -->
<button class="status {kind}" data-testid="status" data-status={kind} {onclick} aria-label="{t('settings')}: {label}">
  {label}
</button>

<style>
  .status {
    position: relative;
    min-height: 2.4rem;
    padding: 0 1rem;
    border-radius: 0.8rem;
    border: 1px solid var(--line);
    background: color-mix(in oklab, var(--background) 60%, transparent);
    color: color-mix(in oklab, var(--text) 82%, transparent);
    font-size: 0.9rem;
    font-weight: 650;
    letter-spacing: 0.01em;
    white-space: nowrap;
    overflow: hidden;
    transition:
      background-color 0.35s ease,
      color 0.35s ease,
      border-color 0.35s ease;
  }

  .live {
    border-color: transparent;
    background: #8ee3a3;
    color: #0b2514;
  }

  .connecting,
  .reconnecting {
    border-color: transparent;
    background: #ffd27a;
    color: #2b1d00;
  }

  .offline {
    border-color: transparent;
    background: #ff8a7a;
    color: #2d0a05;
  }

  /* On the way: the label breathes. Only opacity, so slow phones do not repaint. */
  .connecting::after,
  .reconnecting::after {
    content: '';
    position: absolute;
    inset: 0;
    background: #fff;
    opacity: 0;
    animation: breathe 1.1s ease-in-out infinite;
  }

  @keyframes breathe {
    50% {
      opacity: 0.32;
    }
  }
</style>
