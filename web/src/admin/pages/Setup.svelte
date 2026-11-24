<script lang="ts">
  import { onMount } from 'svelte';
  import { call, type SetupState, type SetupStep } from '../api';
  import { t, type AdminKey } from '../texts';

  let { onfinish }: { onfinish: () => void } = $props();

  let steps = $state<SetupStep[]>([]);
  let running = $state(false);
  let showPlan = $state(false);
  /** The user pressed the button in this visit, so when everything is ready the QR comes next by itself. */
  let installing = false;

  const allDone = $derived(steps.length > 0 && steps.every((s) => s.state === 'done'));

  const labels: Record<SetupState, AdminKey> = {
    unknown: 'stepUnknown',
    done: 'stepDone',
    missing: 'stepMissing',
    running: 'stepRunning',
    needsUser: 'stepNeedsUser',
    failed: 'stepFailed',
  };

  async function load() {
    const setup = await call<{ running: boolean; steps: SetupStep[] }>('GET', '/setup');
    steps = setup.steps;
    running = setup.running;
    if (installing && !running) {
      installing = false;
      if (allDone) {
        await finish();
      }
    }
  }

  async function check() {
    await call('POST', '/setup/check');
    await load();
  }

  async function run(step: string | null) {
    running = installing = true;
    await call('POST', '/setup/run', { step });
    await load();
  }

  async function finish() {
    await call('POST', '/setup/finish');
    onfinish();
  }

  onMount(() => {
    void check();
    const timer = setInterval(() => void load(), 1000);
    return () => clearInterval(timer);
  });
</script>

<div class="page">
  <div>
    <h1>{t('setupTitle')}</h1>
    <p class="muted">{t('setupHint')}</p>
  </div>

  <div class="row">
    {#if allDone}
      <span data-testid="setup-done">{t('setupDone')}</span>
      <button class="primary" onclick={finish}>{t('setupFinish')}</button>
    {:else}
      <button class="primary" data-testid="install-all" disabled={running} onclick={() => run(null)}>
        {running ? t('installing') : t('installAll')}
      </button>
      <button disabled={running} onclick={check}>{t('checkAgain')}</button>
      <button data-testid="show-plan" onclick={() => (showPlan = !showPlan)}>{t('showPlan')}</button>
    {/if}
  </div>

  <ol class="group">
    {#each steps as step (step.id)}
      <li class={step.state} data-testid="step-{step.id}" data-state={step.state}>
        <div>
          <strong>{step.title}</strong>
          <span class="state">{t(labels[step.state])}</span>
        </div>
        {#if step.message}<p class="muted">{step.message}</p>{/if}
        {#if showPlan && step.state !== 'done'}<p class="plan">{step.plan}</p>{/if}
        {#if step.state !== 'done' && step.state !== 'running'}
          <div class="row">
            {#if step.link}<a href={step.link} target="_blank" rel="noreferrer">{t('openLink')}</a>{/if}
            <button disabled={running} onclick={() => run(step.id)}>{t('doStep')}</button>
          </div>
        {/if}
      </li>
    {/each}
  </ol>
</div>

<style>
  ol {
    margin: 0;
    list-style: none;
  }

  li {
    display: grid;
    gap: 0.4rem;
    padding-bottom: 0.9rem;
    border-bottom: 1px solid var(--line);
  }

  li:last-child {
    padding-bottom: 0;
    border: 0;
  }

  li > div:first-child {
    display: flex;
    justify-content: space-between;
  }

  li p {
    overflow-wrap: anywhere;
  }

  li button {
    padding: 0.4rem 0.9rem;
  }

  a {
    color: var(--accent);
    font-weight: 600;
  }

  .state {
    color: var(--muted);
  }

  .done .state {
    color: var(--good);
  }

  .running .state,
  .needsUser .state {
    color: var(--warn);
  }

  .failed .state {
    color: var(--bad);
  }

  .plan {
    font: 400 0.75rem/1.6 var(--readout);
    color: var(--muted);
  }
</style>
