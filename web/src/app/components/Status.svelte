<script lang="ts">
  import { t } from '../../lib/i18n';
  import { qualityNames } from '../../lib/qualityNames';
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

<button class="status {kind}" data-testid="status" data-status={kind} {onclick} aria-label="{t('quality')}: {label}">
  <span class="dot"></span>
  <span>{label}</span>
  {#if kind === 'live'}
    <span class="detail" data-testid="status-quality">{t(qualityNames[app.quality])}</span>
  {/if}
</button>

<style>
  .status {
    display: flex;
    align-items: center;
    gap: 0.5rem;
    min-height: 2.5rem;
    padding: 0 0.85rem;
    border-radius: 1.25rem;
    background: color-mix(in oklab, var(--background) 62%, transparent);
    backdrop-filter: blur(14px);
    font-size: 0.88rem;
    font-weight: 600;
    white-space: nowrap;
  }

  .detail {
    font: 400 0.66rem var(--readout);
    opacity: 0.75;
  }

  .dot {
    width: 0.55rem;
    height: 0.55rem;
    border-radius: 50%;
    background: var(--muted);
  }

  .live .dot {
    background: #7be08f;
  }

  .offline .dot {
    background: #ff6b5e;
  }

  .connecting .dot,
  .reconnecting .dot {
    background: #ffc857;
    animation: blink 1s ease-in-out infinite;
  }

  @keyframes blink {
    50% {
      opacity: 0.25;
    }
  }
</style>
