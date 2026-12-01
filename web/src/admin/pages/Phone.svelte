<script lang="ts">
  import { onMount } from 'svelte';
  import { language } from '../../lib/i18n';
  import { phoneStep } from '../../lib/phoneSteps';
  import { call, type PairingLink, type Status } from '../api';
  import { t } from '../texts';

  let { status, onsetup, ondone }: { status: Status; onsetup: () => void; ondone: () => void } = $props();

  let link = $state<PairingLink | null>(null);

  /** Phones there were when the page was opened, to notice the new one. */
  // svelte-ignore state_referenced_locally
  let devicesBefore = $state(status.devices);

  const step = $derived(phoneStep({ reachable: status.peers?.online ?? false, paired: status.devices > devicesBefore }));

  const numbers = { pc: 0, pair: 1, done: 2 } as const;
  const number = $derived(numbers[step]);

  const time = (iso: string) => new Date(iso).toLocaleTimeString(language, { hour: '2-digit', minute: '2-digit' });

  async function createLink() {
    link = await call<PairingLink>('POST', '/pairing/link');
  }

  function another() {
    link = null;
    devicesBefore = status.devices; // and with it comes the new code
  }

  // The code only lasts some minutes, so it is made when it is going to be seen.
  $effect(() => {
    if (step === 'pair' && !link) {
      void createLink();
    }
  });

  onMount(() => {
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
</style>
