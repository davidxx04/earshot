<script lang="ts">
  import { t } from '../../lib/i18n';
  import { app } from '../store.svelte';
  import Message from './Message.svelte';
</script>

<Message title={t('offlineTitle')} text={t('offlineHint')}>
  <button class="fix" data-testid="how-to-fix" onclick={() => app.openHelp()}>{t('howToFix')}</button>
  <button class="retry" data-testid="retry" onclick={() => app.retry()}>{t('retry')}</button>
</Message>

<style>
  button {
    min-height: 3.4rem;
    border-radius: 1.7rem;
    font: 500 1.02rem/1 var(--body);
  }

  .fix {
    background: var(--accent);
    color: var(--on-accent);
  }

  .retry {
    border: 1px solid var(--line);
  }
</style>
