<script lang="ts">
  import { onMount } from 'svelte';
  import { call } from '../api';
  import { t } from '../texts';

  let lines = $state<string[]>([]);

  onMount(() => {
    const load = async () => (lines = (await call<string[]>('GET', '/log')).reverse());
    void load();
    const timer = setInterval(() => void load(), 2000);
    return () => clearInterval(timer);
  });
</script>

<div class="page">
  <h1>{t('log')}</h1>
  <pre data-testid="log">{lines.join('\n')}</pre>
</div>

<style>
  .page {
    max-width: none;
  }

  pre {
    margin: 0;
    padding: 1.2rem;
    border-radius: 1rem;
    background: var(--panel);
    font: 400 0.72rem/1.7 var(--readout);
    white-space: pre-wrap;
    overflow-wrap: anywhere;
  }
</style>
