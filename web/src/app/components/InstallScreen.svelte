<script lang="ts">
  import { t } from '../../lib/i18n';
  import { installer } from '../installer.svelte';
  import Message from './Message.svelte';
</script>

<!-- On a phone the browser only installs the app: it is used from the home screen. -->
<div class="screen" data-testid="install-screen" data-step={installer.step}>
  <Message title={t('installTitle')} text={installer.step === 'installed' ? t('installDone') : t('installWhy')}>
    {#if installer.step === 'button'}
      <button data-testid="install" onclick={() => installer.install()}>{t('install')}</button>
    {:else if installer.step === 'menu'}
      <p class="menu" data-testid="install-menu">{t('installMenu')}</p>
    {/if}
  </Message>
</div>

<style>
  .screen {
    height: 100%;
  }

  button {
    min-height: 3.6rem;
    border-radius: 1.2rem;
    background: var(--accent);
    color: var(--on-accent);
    font: 750 1.5rem var(--title);
  }

  .menu {
    padding: 1rem 1.1rem;
    border-radius: 1.2rem;
    background: color-mix(in oklab, var(--background) 70%, transparent);
    text-wrap: pretty;
  }
</style>
