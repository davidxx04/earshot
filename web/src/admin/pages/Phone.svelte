<script lang="ts">
  import { onMount } from 'svelte';
  import { language } from '../../lib/i18n';
  import { phoneStep } from '../../lib/phoneSteps';
  import { call, type PairingLink, type Qr, type Status } from '../api';
  import { t } from '../texts';

  let { status, onsetup, ondone }: { status: Status; onsetup: () => void; ondone: () => void } = $props();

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

  const numbers = { pc: 0, tailscale: 1, pair: 2, done: 3 } as const;
  const number = $derived(numbers[step]);

  const address = $derived(
    `https://${status.tailscale.dnsName}${status.tailscale.route === 443 ? '' : `:${status.tailscale.route}`}`,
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
    if (step === 'pair') {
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

{#snippet waiting()}
  <p class="waiting"><span class="dot"></span>{t('waitingPhone')}</p>
{/snippet}

<div class="page" data-testid="phone-step" data-step={step}>
  <div>
    <h1>{t('phone')}</h1>
    {#if number > 0}<p class="muted">{t('stepOf', number)}</p>{/if}
  </div>

  {#if step === 'pc'}
    <section class="group">
      <p>{t('phonePcFirst')}</p>
      <div><button class="primary" data-testid="go-setup" onclick={onsetup}>{t('continue')}</button></div>
    </section>
  {:else if step === 'tailscale'}
    <div class="qr" data-testid="tailscale-qr">
      {#if getTailscale}{@render picture(getTailscale.svg)}{/if}
      <div>
        <h2>{t('phoneStep1')}</h2>
        <ol>
          <li>{t('tailscaleScan')}</li>
          <li>{status.tailscale.account ? t('tailscaleSignIn', status.tailscale.account) : t('tailscaleSignInSame')}</li>
          <li>{t('tailscaleVpn')}</li>
        </ol>
        {@render waiting()}
        <button class="quiet" data-testid="skip-tailscale" onclick={() => (skipped = true)}>{t('tailscaleSkip')}</button>
      </div>
    </div>
  {:else if step === 'pair'}
    {#if link}
      <div class="qr">
        <div class="code-picture" data-testid="qr" data-url={link.url}>{@render picture(link.svg)}</div>
        <div>
          <h2>{t('phoneStep2')}</h2>
          <p>{t('qrHint')}</p>
          {@render waiting()}
          <p class="muted">{t('qrExpires', time(link.expires))}</p>
          <button class="quiet" onclick={createLink}>{t('newQr')}</button>
        </div>
      </div>
    {/if}
    <details class="group">
      <summary>{t('codeTitle')}</summary>
      {#if code}
        <p>{t('codeHint', address)}</p>
        <p class="code" data-testid="code">{code.code}</p>
        <p class="muted">{t('qrExpires', time(code.expires))}</p>
      {/if}
      <div><button data-testid="new-code" onclick={createCode}>{t('newCode')}</button></div>
    </details>
  {:else}
    <section class="group">
      <h2>{t('phoneStep3')}</h2>
      <p class="good">{t('phoneDone')}</p>
      <p>{t('phoneInstall')}</p>
      <div class="row">
        <button class="primary" data-testid="phone-finish" onclick={ondone}>{t('finish')}</button>
        <button data-testid="another-phone" onclick={another}>{t('phoneAnother')}</button>
      </div>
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
    font-size: 1.05rem;
  }

  summary {
    cursor: pointer;
    font-weight: 600;
  }

  .quiet {
    background: none;
    color: var(--muted);
    padding-left: 0;
  }

  .waiting {
    display: flex;
    align-items: center;
    gap: 0.6rem;
    color: var(--warn);
  }

  .dot {
    width: 0.6rem;
    height: 0.6rem;
    border-radius: 50%;
    background: currentColor;
    animation: pulse 1.2s ease-in-out infinite;
  }

  @keyframes pulse {
    50% {
      opacity: 0.25;
    }
  }

  .group .primary {
    background: var(--accent);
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
