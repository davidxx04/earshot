<script lang="ts">
  import { onMount } from 'svelte';
  import { language } from '../../lib/i18n';
  import { call, type PairingLink, type Status } from '../api';
  import { t } from '../texts';

  let { status }: { status: Status } = $props();

  let link = $state<PairingLink | null>(null);
  let code = $state<{ code: string; expires: string } | null>(null);

  const address = $derived(
    status.tailscale.route !== null
      ? `https://${status.tailscale.dnsName}${status.tailscale.route === 443 ? '' : `:${status.tailscale.route}`}`
      : `http://localhost:${status.ports.public}`,
  );

  const time = (iso: string) => new Date(iso).toLocaleTimeString(language, { hour: '2-digit', minute: '2-digit' });

  async function createLink() {
    link = await call<PairingLink>('POST', '/pairing/link');
  }

  async function createCode() {
    code = await call('POST', '/pairing/code');
  }

  onMount(() => void createLink());
</script>

<div class="page">
  <h1>{t('phone')}</h1>
  {#if link}
    <div class="qr">
      <img src="data:image/svg+xml;utf8,{encodeURIComponent(link.svg)}" alt="QR" data-testid="qr" data-url={link.url} />
      <div>
        <p>{t('qrHint')}</p>
        {#if !link.remote}<p class="warn">{t('qrLocal')}</p>{/if}
        <p class="muted">{t('qrExpires', time(link.expires))}</p>
        <button onclick={createLink}>{t('newQr')}</button>
      </div>
    </div>
  {/if}

  <section class="group">
    <h2>{t('codeTitle')}</h2>
    {#if code}
      <p>{t('codeHint', address)}</p>
      <p class="code" data-testid="code">{code.code}</p>
      <p class="muted">{t('qrExpires', time(code.expires))}</p>
    {/if}
    <div><button data-testid="new-code" onclick={createCode}>{t('newCode')}</button></div>
  </section>
</div>

<style>
  .qr {
    display: flex;
    flex-wrap: wrap;
    gap: 2rem;
    align-items: center;
  }

  .qr img {
    width: 17rem;
    padding: 0.6rem;
    border-radius: 1.2rem;
    background: #fff;
  }

  .qr div {
    flex: 1;
    min-width: 15rem;
    display: grid;
    justify-items: start;
    gap: 0.8rem;
  }

  .warn {
    color: var(--warn);
  }

  .code {
    font: 500 2.6rem/1 var(--readout);
    letter-spacing: 0.12em;
  }
</style>
