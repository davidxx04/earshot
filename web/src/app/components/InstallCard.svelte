<script lang="ts">
  import Icon from '../../lib/Icon.svelte';
  import { t } from '../../lib/i18n';
  import { installer } from '../installer.svelte';
</script>

{#if installer.offer !== 'none'}
  <aside data-testid="install-card" data-offer={installer.offer}>
    <p>{installer.offer === 'button' ? t('installText') : t('installMenu')}</p>
    {#if installer.offer === 'button'}
      <button class="install" data-testid="install" onclick={() => installer.install()}>{t('install')}</button>
    {/if}
    <button class="close" aria-label={t('close')} data-testid="install-close" onclick={() => installer.dismiss()}><Icon name="close" size={20} /></button>
  </aside>
{/if}

<style>
  aside {
    display: flex;
    align-items: center;
    gap: 0.6rem;
    padding: 0.5rem 0.4rem 0.5rem 1rem;
    border-radius: 1.2rem;
    background: color-mix(in oklab, var(--background) 70%, transparent);
    backdrop-filter: blur(14px);
    font-size: 0.92rem;
  }

  p {
    flex: 1;
    text-wrap: pretty;
  }

  .install {
    min-height: 2.75rem;
    padding: 0 1.1rem;
    border-radius: 1rem;
    background: var(--accent);
    color: var(--on-accent);
    font-weight: 700;
  }

  .close {
    width: 2.75rem;
    height: 2.75rem;
    display: grid;
    place-items: center;
    color: var(--muted);
  }
</style>
