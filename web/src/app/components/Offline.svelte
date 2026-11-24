<script lang="ts">
  import { t } from '../../lib/i18n';
  import { app } from '../store.svelte';
  import Message from './Message.svelte';
</script>

<Message title={t('offlineTitle')} text={t('offlineHint')}>
  <button data-testid="retry" onclick={() => app.retry()}>{t('retry')}</button>
</Message>

<style>
  button {
    min-height: 3.6rem;
    border-radius: 1.2rem;
    background: var(--accent);
    color: var(--on-accent);
    font: 750 1.5rem var(--title);
  }
</style>
