<script lang="ts">
  import { EXTENSION_PAGE } from '../../lib/extension';
  import { call, type Status } from '../api';
  import { t } from '../texts';
  import Phones from './Phones.svelte';

  let {
    status,
    refresh,
    ongo,
  }: { status: Status; refresh: () => Promise<void>; ongo: (page: 'setup' | 'phone' | 'settings') => void } = $props();

  /** What is still missing, so it is never necessary to look for it. Only what tells the user something is listed. */
  const todo = $derived(status.tailscale.route === null ? 'setup' : status.devices === 0 ? 'phone' : null);

  type Tone = 'good' | 'warn' | 'bad' | 'none';

  /** Only where Spicetify is installed, or where its extension already talks to Earshot. */
  const extension = $derived.by((): { value: string; tone: Tone } | null => {
    const { available, installed, connected, state, error } = status.extension;
    if (connected) return { value: t('extensionConnected'), tone: 'good' };
    if (!available) return null;
    if (state === 'installing') return { value: t('extensionInstalling'), tone: 'none' };
    if (installed) return { value: t('extensionInstalled'), tone: 'good' };
    if (state === 'failed') return { value: t('extensionFailed', error ?? ''), tone: 'bad' };
    return { value: t('extensionMissing'), tone: 'warn' };
  });

  /** The offer to install it: Spicetify is there, the extension is not, and nothing is being installed. */
  const offer = $derived(
    status.extension.available && !status.extension.installed && !status.extension.connected && status.extension.state !== 'installing',
  );

  async function installExtension() {
    await call('POST', '/extension/install');
    await refresh();
  }

  const rows = $derived.by((): { name: string; value: string; tone: Tone }[] => {
    const { audio, bridge, tailscale, ports } = status;
    return [
      audio.error
        ? { name: t('audioSource'), value: t('sourceError', audio.error), tone: 'bad' }
        : { name: t('audioSource'), value: audio.cable ? t('sourceCable') : t('sourceLoopback'), tone: audio.cable ? 'good' : 'warn' },
      bridge.error
        ? { name: t('bridge'), value: bridge.error, tone: 'warn' }
        : {
            name: t('bridge'),
            value: bridge.connected ? t('bridgeConnected') : ports.bridge ? t('bridgeWaiting', ports.bridge) : t('bridgeOff'),
            tone: bridge.connected ? 'good' : 'none',
          },
      {
        name: t('tailscale'),
        value: !tailscale.installed
          ? t('tsMissing')
          : !tailscale.signedIn
            ? t('tsSignedOut')
            : tailscale.route === null
              ? t('tsNoRoute')
              : tailscale.funnel
                ? t('tsFunnel', tailscale.route)
                : `${t('tsReady')}: ${tailscale.dnsName}`,
        tone: tailscale.funnel ? 'bad' : tailscale.route === null ? 'warn' : 'good',
      },
      ...(extension ? [{ name: t('extension'), ...extension }] : []),
    ];
  });

  async function toggleStreaming() {
    await call('POST', `/streaming/${status.streamingPaused ? 'resume' : 'pause'}`);
    await refresh();
  }
</script>

<div class="page">
  <div class="heading">
    <p class="muted" data-testid="listeners">{status.listeners > 0 ? t('listening', status.listeners) : t('nobody')}</p>
    <h1>{status.media.title ?? t('nothing')}</h1>
    {#if status.media.artist}<p class="muted">{status.media.artist}</p>{/if}
    {#if status.remoteView}<p class="warn">{t('remoteOpen')}</p>{/if}
    {#if status.pausedByEarshot}<p class="warn">{t('pausedByEarshot')}</p>{/if}
    {#if status.restartPending}<p class="warn">{t('restartPending')}</p>{/if}
  </div>

  {#if todo}
    <section class="todo" data-testid="todo" data-page={todo}>
      <p>{t(todo === 'setup' ? 'todoSetup' : 'todoPhone')}</p>
      <button class="primary" onclick={() => ongo(todo)}>{t('continue')}</button>
    </section>
  {/if}

  {#if offer && !todo}
    <section class="todo" data-testid="extension-offer">
      <p>
        {t('extensionOffer')}
        <a href={EXTENSION_PAGE} target="_blank" rel="noreferrer">{t('extensionHow')}</a>
      </p>
      <button class="primary" data-testid="extension-install" onclick={installExtension}>
        {status.extension.state === 'failed' ? t('extensionRetry') : t('extensionInstall')}
      </button>
    </section>
  {/if}

  <dl>
    {#each rows as row (row.name)}
      <div>
        <dt>{row.name}</dt>
        <dd class={row.tone}>{row.value}</dd>
      </div>
    {/each}
  </dl>

  <Phones count={status.devices} onadd={() => ongo('phone')} />

  <div class="footer">
    <button class="start" data-testid="open-settings" onclick={() => ongo('settings')}>{t('settings')}</button>
    <button onclick={toggleStreaming}>{status.streamingPaused ? t('resumeStreaming') : t('pauseStreaming')}</button>
  </div>
</div>

<style>
  .todo a {
    color: inherit;
    text-underline-offset: 0.15em;
  }

  .todo {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    justify-content: space-between;
    gap: 1rem;
    padding: 1rem 1rem 1rem 1.3rem;
    border-radius: 1rem;
    background: var(--raised);
    font-size: 1.05rem;
  }

  dl {
    margin: 0;
    border-top: 1px solid var(--line);
  }

  dl div {
    display: grid;
    grid-template-columns: 11rem 1fr;
    gap: 1rem;
    padding: 0.8rem 0;
    border-bottom: 1px solid var(--line);
  }

  dt {
    color: var(--muted);
  }

  dd {
    margin: 0;
    overflow-wrap: anywhere;
  }

  .good {
    color: var(--good);
  }

  .warn {
    color: var(--warn);
  }

  .bad {
    color: var(--bad);
  }
</style>
