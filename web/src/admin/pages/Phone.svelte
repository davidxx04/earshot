<script lang="ts">
  import { onMount } from 'svelte';
  import { language } from '../../lib/i18n';
  import { phoneStep } from '../../lib/phoneSteps';
  import { call, type PairingLink, type Qr, type Status } from '../api';
  import { t } from '../texts';

  let { status, onsetup }: { status: Status; onsetup: () => void } = $props();

  let link = $state<PairingLink | null>(null);
  let code = $state<{ code: string; expires: string } | null>(null);
  let getTailscale = $state<Qr | null>(null);
  let skipped = $state(false);

  /** Phones there were when the page was opened, to notice the new one. */
  // svelte-ignore state_referenced_locally
  let devicesBefore = $state(status.devices);

  const step = $derived(
    phoneStep({
      reachable: status.tailscale.route !== null,
      phoneOnline: status.tailscale.phones.some((phone) => phone.online),
      skipped,
      paired: status.devices > devicesBefore,
    }),
  );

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

  function another() {
    link = null;
    code = null;
    devicesBefore = status.devices; // and with it comes the new code
  }

  // The code only lasts some minutes, and installing Tailscale may take longer. So it is made when it is going to be seen.
  $effect(() => {
    if (step === 'pair' || step === 'pc') {
      void createLink();
    }
  });

  // Once here there is no way back: a phone that disconnects for a moment must not take away the code it is going to scan.
  $effect(() => {
    if (step === 'pair') {
      skipped = true;
    }
  });

  onMount(() => {
    void call<Qr>('GET', '/pairing/tailscale').then((qr) => (getTailscale = qr));
    const timer = setInterval(() => {
      if (link && Date.parse(link.expires) <= Date.now()) {
        void createLink();
      }
    }, 5000);
    return () => clearInterval(timer);
  });
</script>

{#snippet picture(svg: string)}
  <img src="data:image/svg+xml;utf8,{encodeURIComponent(svg)}" alt="QR" />
{/snippet}

<div class="page" data-testid="phone-step" data-step={step}>
  <h1>{t('phone')}</h1>

  {#if step === 'done'}
    <p class="good">{t('phoneDone')}</p>
    <p>{t('phoneInstall')}</p>
    <div><button data-testid="another-phone" onclick={another}>{t('phoneAnother')}</button></div>
  {:else if step === 'tailscale'}
    <div class="qr" data-testid="tailscale-qr">
      {#if getTailscale}{@render picture(getTailscale.svg)}{/if}
      <div>
        <h2>{t('phoneStep1')}</h2>
        <ol>
          <li>{t('tailscaleScan')}</li>
          <li>{status.tailscale.account ? t('tailscaleSignIn', status.tailscale.account) : t('tailscaleSignInSame')}</li>
        </ol>
        <p class="muted">{t('tailscaleWaiting')}</p>
        <button data-testid="skip-tailscale" onclick={() => (skipped = true)}>{t('tailscaleSkip')}</button>
      </div>
    </div>
  {:else if link}
    <div class="qr">
      <div class="code-picture" data-testid="qr" data-url={link.url}>{@render picture(link.svg)}</div>
      <div>
        {#if step === 'pair'}
          <h2>{t('phoneStep2')}</h2>
          <p>{t('qrHint')}</p>
        {:else}
          <p class="warn">{t('qrLocal')}</p>
          <button class="primary" data-testid="go-setup" onclick={onsetup}>{t('qrGoSetup')}</button>
        {/if}
        <p class="muted">{t('qrExpires', time(link.expires))}</p>
        <button onclick={createLink}>{t('newQr')}</button>
      </div>
    </div>
  {/if}

  {#if step === 'pair' || step === 'pc'}
    <section class="group">
      <h2>{t('codeTitle')}</h2>
      {#if code}
        <p>{t('codeHint', address)}</p>
        <p class="code" data-testid="code">{code.code}</p>
        <p class="muted">{t('qrExpires', time(code.expires))}</p>
      {/if}
      <div><button data-testid="new-code" onclick={createCode}>{t('newCode')}</button></div>
    </section>
  {/if}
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

  .qr > div:last-child {
    flex: 1;
    min-width: 15rem;
    display: grid;
    justify-items: start;
    gap: 0.8rem;
  }

  .code-picture {
    display: grid;
  }

  ol {
    margin: 0;
    padding-left: 1.2rem;
    display: grid;
    gap: 0.5rem;
  }

  .warn {
    color: var(--warn);
  }

  .good {
    color: var(--good);
    font-size: 1.3rem;
  }

  .code {
    font: 500 2.6rem/1 var(--readout);
    letter-spacing: 0.12em;
  }
</style>
