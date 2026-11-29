<script lang="ts">
  import { onMount } from 'svelte';
  import { call, type SetupState, type SetupStep } from '../api';
  import { askFor, currentStep, needsRestart, titleKey } from '../setupGuide';
  import { t, type AdminKey } from '../texts';

  let { onfinish }: { onfinish: () => void } = $props();

  let steps = $state<SetupStep[]>([]);
  let running = $state(false);
  let showPlan = $state(false);
  /** The user pressed the button in this visit, so when everything is ready the phone comes next by itself. */
  let installing = false;

  const allDone = $derived(steps.length > 0 && steps.every((s) => s.state === 'done'));
  const current = $derived(currentStep(steps));
  const ask = $derived(current ? askFor(current) : null);

  const title = (step: SetupStep) => {
    const key = titleKey(step);
    return key ? t(key) : step.title;
  };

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

  async function run() {
    running = installing = true;
    await call('POST', '/setup/run', { step: null });
    await load();
  }

  async function finish() {
    await call('POST', '/setup/finish');
    onfinish();
  }

  async function restart() {
    await call('POST', '/system/restart');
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

  {#if current && ask}
    <section class="ask {current.state}" data-testid="setup-ask" data-step={current.id}>
      <p><strong>{title(current)}:</strong> {t(ask)}</p>
      {#if current.message && current.state !== 'running'}<p class="muted detail">{current.message}</p>{/if}
      {#if current.link || needsRestart(current)}
        <div class="row">
          {#if current.link}<a class="button" href={current.link} target="_blank" rel="noreferrer">{t('openPage')}</a>{/if}
          {#if needsRestart(current)}<button data-testid="restart" onclick={restart}>{t('restartNow')}</button>{/if}
        </div>
      {/if}
    </section>
  {/if}

  <div class="row">
    {#if allDone}
      <span data-testid="setup-done">{t('setupDone')}</span>
      <button class="primary" onclick={finish}>{t('continue')}</button>
    {:else}
      <button class="primary" data-testid="install-all" disabled={running} onclick={run}>
        {running ? t('installing') : t('continue')}
      </button>
      <button class="quiet" data-testid="show-plan" onclick={() => (showPlan = !showPlan)}>{t('showPlan')}</button>
    {/if}
  </div>

  <ol class="group">
    {#each steps as step (step.id)}
      <li class={step.state} data-testid="step-{step.id}" data-state={step.state}>
        <div>
          <strong>{title(step)}</strong>
          <span class="state">{t(labels[step.state])}</span>
        </div>
        {#if step.message && step.state === 'running' && !askFor(step)}<p class="muted">{step.message}</p>{/if}
        {#if showPlan && step.state !== 'done'}<p class="plan">{step.plan}</p>{/if}
      </li>
    {/each}
  </ol>
</div>

<style>
  .ask {
    display: grid;
    gap: 0.8rem;
    padding: 1.1rem 1.3rem;
    border: 2px solid var(--accent);
    border-radius: 1rem;
    background: var(--panel);
    font-size: 1.1rem;
  }

  .ask.failed {
    border-color: var(--bad);
  }

  .detail {
    font-size: 0.85rem;
    overflow-wrap: anywhere;
  }

  .button {
    padding: 0.65rem 1.15rem;
    border-radius: 0.8rem;
    background: var(--accent);
    color: var(--on-accent);
    font-weight: 600;
    text-decoration: none;
  }

  .ask button {
    background: var(--line);
  }

  .quiet {
    background: none;
    color: var(--muted);
  }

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
