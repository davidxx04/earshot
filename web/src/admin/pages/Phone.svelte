<script lang="ts">
  import { onMount } from 'svelte';
  import icon from '../../../public/icons/icon.svg?raw';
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

{#snippet picture(svg: string, alt: string)}
  <img src="data:image/svg+xml;utf8,{encodeURIComponent(svg)}" {alt} />
{/snippet}

{#snippet waiting()}
  <p class="waiting"><span class="dot"></span>{t('waitingPhone')}</p>
{/snippet}

<div class="page" data-testid="phone-step" data-step={step}>
  <div class="heading">
    <h1>{t('phone')}</h1>
    {#if step === 'tailscale' || step === 'pair'}<p class="muted">{t('phoneTwoCodes')}</p>{/if}
  </div>

  {#if step === 'pc'}
    <p class="lead">{t('phonePcFirst')}</p>
    <div class="footer">
      <button class="primary" data-testid="go-setup" onclick={onsetup}>{t('continue')}</button>
    </div>
  {:else if step === 'tailscale' || step === 'pair'}
    <!-- Both codes are always in view, side by side: the user looks at the phone while the page goes on, and has to see at once
         that the first one is done and that the other is a new one. -->
    <div class="codes" class:second={step === 'pair'}>
      {#if step === 'tailscale'}
        <section class="card" data-testid="tailscale-qr" data-state="open">
          <span class="tag">{t('codeOf', 1)}</span>
          <h2>{t('phoneStep1')}</h2>
          <div class="scan">
            <div class="picture">{#if getTailscale}{@render picture(getTailscale.svg, 'QR')}{/if}</div>
            <ol>
              <li>{t('tailscaleScan')}</li>
              <li>{status.tailscale.account ? t('tailscaleSignIn', status.tailscale.account) : t('tailscaleSignInSame')}</li>
              <li>{t('tailscaleVpn')}</li>
            </ol>
          </div>
        </section>
        <section class="card closed" data-testid="earshot-qr" data-state="locked">
          <span class="tag">{t('codeOf', 2)}</span>
          <svg class="mark" viewBox="0 0 24 24" aria-hidden="true"><rect x="5" y="11" width="14" height="9" rx="2.2" /><path d="M8 11V8a4 4 0 0 1 8 0v3" /></svg>
          <h2>{t('phoneStep2Locked')}</h2>
          <p class="muted">{t('phoneStep2Wait')}</p>
        </section>
      {:else}
        <section class="card closed" data-testid="tailscale-qr" data-state="done">
          <span class="tag">{t('codeOf', 1)}</span>
          <svg class="mark done" viewBox="0 0 24 24" aria-hidden="true"><circle cx="12" cy="12" r="11" /><path d="M7 12.6 10.4 16 17 8.8" /></svg>
          <h2>{t('phoneStep1Done')}</h2>
        </section>
        <section class="card earshot" data-testid="earshot-qr" data-state="open">
          <span class="tag">{t('codeOf', 2)}</span>
          <h2>{t('phoneStep2')}</h2>
          <div class="scan">
            <div class="picture">
              {#if link}
                <div data-testid="qr" data-url={link.url}>{@render picture(link.svg, 'QR')}</div>
                <span class="logo">{@render picture(icon, '')}</span>
              {/if}
            </div>
            <div class="words">
              <p>{t('qrHint')}</p>
              {#if link}<p class="muted">{t('qrExpires', time(link.expires))}</p>{/if}
            </div>
          </div>
        </section>
      {/if}
    </div>
    {#if step === 'pair'}
      <details class="group">
        <summary>{t('codeTitle')}</summary>
        {#if code}
          <p>{t('codeHint', address)}</p>
          <p class="code" data-testid="code">{code.code}</p>
          <p class="muted">{t('qrExpires', time(code.expires))}</p>
        {/if}
        <div><button data-testid="new-code" onclick={createCode}>{t('newCode')}</button></div>
      </details>
    {/if}
    <div class="footer">
      {@render waiting()}
      {#if step === 'pair'}
        <button onclick={createLink}>{t('newQr')}</button>
      {:else}
        <button class="quiet" data-testid="skip-tailscale" onclick={() => (skipped = true)}>{t('tailscaleSkip')}</button>
      {/if}
    </div>
  {:else}
    <div class="heading">
      <h2>{t('phoneStep3')}</h2>
      <p class="good">{t('phoneDone')}</p>
      <p>{t('phoneInstall')}</p>
    </div>
    <div class="footer">
      <button data-testid="another-phone" onclick={another}>{t('phoneAnother')}</button>
      <button class="primary" data-testid="phone-finish" onclick={ondone}>{t('finish')}</button>
    </div>
  {/if}
</div>

<style>
  .lead {
    max-width: 34rem;
    font-size: 1.1rem;
  }

  /* The code to scan now takes the room, and it changes sides: first on the left, then on the right. */
  .codes {
    display: grid;
    grid-template-columns: minmax(0, 2.6fr) minmax(0, 1fr);
    gap: 1rem;
  }

  .codes.second {
    grid-template-columns: minmax(0, 1fr) minmax(0, 2.6fr);
  }

  .card {
    display: grid;
    align-content: start;
    justify-items: start;
    gap: 0.9rem;
    min-height: 21rem;
    padding: 1.5rem;
    border-radius: 1.4rem;
    background: var(--panel);
  }

  .card h2 {
    font-size: 1.3rem;
  }

  .card.closed {
    background: none;
    box-shadow: inset 0 0 0 1px var(--line);
  }

  .card.closed h2 {
    font-size: 1.05rem;
  }

  /* The code of Earshot is on the light metal of its logo, so it never looks like the one before. */
  .card.earshot {
    --muted: #565c66;
    background: var(--button);
    color: var(--on-button);
    animation: open 420ms var(--ease-out);
  }

  .card.earshot .tag {
    background: var(--on-button);
    color: var(--button);
  }

  @keyframes open {
    from {
      opacity: 0;
      transform: translateX(-1.5rem);
    }
  }

  @media (prefers-reduced-motion: reduce) {
    .card.earshot {
      animation: none;
    }
  }

  .mark {
    width: 2.6rem;
    margin-top: 0.6rem;
    fill: none;
    stroke: var(--muted);
    stroke-width: 1.5;
    stroke-linecap: round;
    stroke-linejoin: round;
  }

  .mark.done {
    stroke: #08391f;
    stroke-width: 2;
  }

  .mark.done circle {
    fill: var(--good);
    stroke: none;
  }

  .scan {
    display: flex;
    flex-wrap: wrap;
    gap: 1.6rem;
    align-items: center;
  }

  .scan > :last-child {
    flex: 1;
    min-width: 13rem;
  }

  .words {
    display: grid;
    gap: 0.9rem;
  }

  .picture {
    position: relative;
    width: 15.5rem;
    aspect-ratio: 1;
    padding: 0.7rem;
    border-radius: 1.1rem;
    background: #fff;
  }

  .picture img {
    display: block;
    width: 100%;
  }

  /* Over the middle of the code, which is made with enough spare data to be read without it. */
  .logo {
    position: absolute;
    inset: 0;
    margin: auto;
    width: 3.3rem;
    height: 3.3rem;
    border-radius: 0.8rem;
    background: #fff;
  }

  ol {
    margin: 0;
    padding-left: 1.2rem;
    display: grid;
    gap: 0.55rem;
    font-size: 1.02rem;
  }

  @media (max-width: 860px) {
    .codes,
    .codes.second {
      grid-template-columns: 1fr;
    }

    .card {
      min-height: 0;
    }
  }

  summary {
    cursor: pointer;
    font-weight: 500;
  }

  .waiting {
    display: flex;
    align-items: center;
    gap: 0.6rem;
    color: var(--muted);
  }

  .dot {
    width: 0.55rem;
    height: 0.55rem;
    border-radius: 50%;
    background: var(--accent);
    animation: pulse 1.2s ease-in-out infinite;
  }

  @keyframes pulse {
    50% {
      opacity: 0.25;
    }
  }

  .good {
    color: var(--good);
    font-size: 1.2rem;
  }

  .code {
    font: 500 2.6rem/1 var(--readout);
    letter-spacing: 0.12em;
  }
</style>
