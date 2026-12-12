<script lang="ts">
  import { t } from '../../lib/i18n';
  import { app } from '../store.svelte';
  import Message from './Message.svelte';

  let code = $state('');
  let working = $state(false);
  let problem = $state('');

  async function connect(event: SubmitEvent) {
    event.preventDefault();
    working = true;
    problem = '';
    const result = await app.pairWithCode(code.trim());
    working = false;
    if (result === 'rejected') {
      problem = t('pairRejected');
    } else if (result === 'tooMany') {
      problem = t('pairTooMany');
    } else if (result === 'unreachable') {
      problem = t('offlineTitle');
    }
  }
</script>

<Message title={t('pairTitle')} text={t('pairHint')}>
  <form onsubmit={connect}>
    <label>
      <span>{t('pairCode')}</span>
      <input data-testid="pair-code" bind:value={code} inputmode="numeric" autocomplete="one-time-code" pattern="[0-9]{'{6}'}" maxlength="6" required />
    </label>
    <button data-testid="pair-submit" disabled={working || code.trim().length !== 6}>{working ? t('pairWorking') : t('pairButton')}</button>
    {#if problem}
      <p class="problem" role="alert">{problem}</p>
    {/if}
  </form>
</Message>

<style>
  form {
    display: grid;
    gap: 0.8rem;
  }

  label span {
    display: block;
    margin-bottom: 0.35rem;
    font-size: 0.9rem;
    color: var(--muted);
  }

  input {
    width: 100%;
    padding: 0.5rem 1rem;
    border: 1px solid var(--line);
    border-radius: 1rem;
    background: var(--surface);
    font: 500 1.9rem var(--title);
    letter-spacing: 0.08em;
    letter-spacing: 0.18em;
  }

  button {
    min-height: 3.6rem;
    border-radius: 1.2rem;
    background: var(--accent);
    color: var(--on-accent);
    font: 750 1.5rem var(--title);
  }

  .problem {
    color: #ffb4a8;
  }
</style>
