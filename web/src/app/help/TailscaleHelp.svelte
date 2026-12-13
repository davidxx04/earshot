<script lang="ts">
  import { onMount } from 'svelte';
  import Icon from '../../lib/Icon.svelte';
  import { t } from '../../lib/i18n';
  import { app } from '../store.svelte';
  import pcImage from './tailscale-pc.svg';
  import phoneImage from './tailscale-phone.svg';

  // Part of the app, not of the PC: it works when the PC cannot be reached, which is when it is needed.
  let dialog: HTMLDialogElement;

  onMount(() => dialog.showModal());

  function retry() {
    app.closeHelp();
    void app.retry();
  }
</script>

<dialog bind:this={dialog} data-testid="tailscale-help" aria-labelledby="help-title" onclose={() => app.closeHelp()}>
  <div class="sheet">
    <header>
      <h2 id="help-title">{t('helpTitle')}</h2>
      <button class="close" aria-label={t('close')} onclick={() => dialog.close()}><Icon name="close" /></button>
    </header>
    <p class="lead">{t('helpLead')}</p>

    <ol>
      <li>
        <span class="step">01 · {t('helpPhone')}</span>
        <p>{t('helpPhoneText')}</p>
        <img src={phoneImage} alt={t('helpPhoneImage')} width="280" height="300" />
      </li>
      <li>
        <span class="step">02 · {t('helpPc')}</span>
        <p>{t('helpPcText')}</p>
        <img src={pcImage} alt={t('helpPcImage')} width="320" height="220" />
      </li>
      <li>
        <span class="step">03 · {t('helpStay')}</span>
        <p>{t('helpStayText')}</p>
      </li>
    </ol>

    <button class="retry" data-testid="help-retry" onclick={retry}>{t('retry')}</button>
  </div>
</dialog>

<style>
  dialog {
    width: 100%;
    max-width: 34rem;
    max-height: 92dvh;
    margin: auto auto 0;
    padding: 0;
    border: 0;
    border-top: 1px solid var(--line);
    background: var(--sheet);
    color: var(--text);
    overflow: auto;
    overscroll-behavior: contain;
  }

  dialog[open] {
    animation: rise 0.28s cubic-bezier(0.2, 0.9, 0.3, 1);
  }

  dialog::backdrop {
    background: rgb(0 0 0 / 0.55);
  }

  @keyframes rise {
    from {
      transform: translateY(30%);
      opacity: 0;
    }
  }

  .sheet {
    display: flex;
    flex-direction: column;
    gap: 1.1rem;
    padding: 1.4rem 1.25rem max(env(safe-area-inset-bottom), 1.4rem);
  }

  header {
    display: flex;
    align-items: flex-start;
    justify-content: space-between;
    gap: 1rem;
  }

  h2 {
    font: 200 1.9rem/1.05 var(--title);
    font-stretch: var(--wide);
    letter-spacing: -0.035em;
  }

  .close {
    width: 2.75rem;
    height: 2.75rem;
    margin: -0.4rem -0.6rem 0 0;
    display: grid;
    place-items: center;
    flex: none;
  }

  .lead {
    color: var(--muted);
  }

  ol {
    list-style: none;
    margin: 0;
    padding: 0;
    display: flex;
    flex-direction: column;
  }

  li {
    display: flex;
    flex-direction: column;
    gap: 0.5rem;
    padding: 1rem 0;
    border-top: 1px solid var(--line);
  }

  .step {
    color: var(--accent);
    font: 350 0.9rem/1.4 var(--body);
    font-stretch: var(--text-width);
  }

  li p {
    font-size: 1.05rem;
  }

  img {
    width: 100%;
    max-width: 14rem;
    height: auto;
    margin-top: 0.3rem;
  }

  .retry {
    min-height: 3.4rem;
    border-radius: 1.7rem;
    background: var(--accent);
    color: var(--on-accent);
    font: 350 1.02rem/1 var(--body);
    font-stretch: var(--text-width);
  }
</style>
