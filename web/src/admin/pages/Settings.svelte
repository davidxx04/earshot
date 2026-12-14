<script lang="ts">
  import { onMount } from 'svelte';
  import { call, type Config, type SetupStep, type UpdateStatus } from '../api';
  import { t, type AdminKey } from '../texts';

  let { refresh, onback }: { refresh: () => Promise<void>; onback: () => void } = $props();

  let config = $state<Config | null>(null);
  let windows = $state<{ processName: string; title: string }[]>([]);
  let saved = $state(false);
  let undone = $state(false);
  let routeLeft = $state(false);
  let remoteStep = $state<SetupStep | null>(null);
  let updates = $state<UpdateStatus | null>(null);
  let checking = $state(false);

  const updateTexts: Record<UpdateStatus['state'], AdminKey> = {
    off: 'updateOff',
    idle: 'updateIdle',
    checking: 'updateChecking',
    upToDate: 'updateUpToDate',
    downloading: 'updateDownloading',
    ready: 'updateReady',
    installing: 'updateInstalling',
    failed: 'updateFailed',
  };

  async function checkUpdates() {
    checking = true;
    try {
      updates = await call<UpdateStatus>('POST', '/updates/check');
    } finally {
      checking = false;
    }
  }

  async function save() {
    config = await call<Config>('PUT', '/config', config);
    saved = true;
    setTimeout(() => (saved = false), 2000);
    await refresh();
  }

  async function setUpRemoteAccess() {
    await call('POST', '/setup/run', { step: 'serve' });
    for (let i = 0; i < 90; i++) {
      await new Promise((done) => setTimeout(done, 1000));
      const setup = await call<{ running: boolean; steps: SetupStep[] }>('GET', '/setup');
      remoteStep = setup.steps.find((s) => s.id === 'serve') ?? null;
      if (!setup.running) {
        break;
      }
    }
    await refresh();
  }

  async function undo() {
    if (confirm(t('undoConfirm'))) {
      routeLeft = !(await call<{ routeRemoved: boolean }>('POST', '/setup/undo')).routeRemoved;
      config = await call<Config>('GET', '/config');
      undone = true;
      await refresh();
    }
  }

  onMount(async () => {
    config = await call<Config>('GET', '/config');
    windows = await call('GET', '/windows');
    updates = await call<UpdateStatus>('GET', '/updates');
  });
</script>

{#snippet check(key: 'switchOutput' | 'autoLevel' | 'autoPause' | 'preventSleep' | 'keepDisplayOn' | 'startWithWindows' | 'autoUpdate', hint: string)}
  <label class="check">
    <input type="checkbox" bind:checked={config![key]} data-testid="config-{key}" />
    <span>{t(key)}{#if hint}<small>{hint}</small>{/if}</span>
  </label>
{/snippet}

{#if config}
  <div class="page">
    <h1>{t('settings')}</h1>

    <section class="group">
      <h2>{t('groupAudio')}</h2>
      {@render check('switchOutput', t('switchOutputHint'))}
      {@render check('autoLevel', t('autoLevelHint'))}
      <label>
        <span>{t('ffmpegPath')}</span>
        <input bind:value={config.ffmpegPath} spellcheck="false" />
      </label>
    </section>

    <section class="group">
      <h2>{t('groupPlayback')}</h2>
      {@render check('autoPause', t('autoPauseHint'))}
      <div class="pair">
        <label><span>{t('grace')}</span><input type="number" min="5" max="600" bind:value={config.graceSeconds} data-testid="config-graceSeconds" /></label>
        <label><span>{t('resumeWindow')}</span><input type="number" min="0" max="48" bind:value={config.resumeWindowHours} /></label>
      </div>
    </section>

    <section class="group">
      <h2>{t('groupPower')}</h2>
      {@render check('preventSleep', '')}
      {@render check('keepDisplayOn', '')}
      {@render check('startWithWindows', '')}
    </section>

    <section class="group">
      <h2>{t('groupRemote')}</h2>
      <label>
        <span>{t('targetProcess')}</span>
        <select bind:value={config.targetProcess}>
          <option value={null}>{t('targetAny')}</option>
          {#if config.targetProcess && !windows.some((w) => w.processName === config!.targetProcess)}
            <option value={config.targetProcess}>{config.targetProcess}</option>
          {/if}
          {#each windows as window (window.processName)}
            <option value={window.processName}>{window.processName}</option>
          {/each}
        </select>
      </label>
    </section>

    <section class="group">
      <h2>{t('groupUpdates')}</h2>
      {@render check('autoUpdate', t('autoUpdateHint'))}
      {#if updates}
        <p class="muted" data-testid="update-status">{t(updateTexts[updates.state], updates.current, updates.latest ?? '', updates.error ?? '')}</p>
        {#if updates.state !== 'off'}
          <div><button data-testid="check-updates" disabled={checking} onclick={checkUpdates}>{t('checkUpdates')}</button></div>
        {/if}
      {/if}
    </section>


    <section class="group">
      <h2>{t('remoteAccess')}</h2>
      <p class="muted">{t('remoteAccessHint')}</p>
      {#if remoteStep}
        <p>{remoteStep.message}</p>
        {#if remoteStep.link}<a href={remoteStep.link} target="_blank" rel="noreferrer">{t('openLink')}</a>{/if}
      {/if}
      <div><button data-testid="remote-access" onclick={setUpRemoteAccess}>{t('remoteAccess')}</button></div>
    </section>

    <section class="group">
      <h2>{t('undoTitle')}</h2>
      <p class="muted">{t('undoHint')}</p>
      <div class="row">
        <button class="danger" data-testid="undo" onclick={undo}>{t('undo')}</button>
        {#if undone}<span data-testid="undone">{t('undone')} {routeLeft ? t('routeLeft') : ''}</span>{/if}
      </div>
    </section>
    <div class="footer">
      <button class="start" data-testid="back" onclick={onback}>{t('back')}</button>
      {#if saved}<span data-testid="saved">{t('saved')}</span>{/if}
      <button class="primary" data-testid="save" onclick={save}>{t('save')}</button>
    </div>
  </div>
{/if}

<style>
  .check {
    display: flex;
    gap: 0.8rem;
    align-items: flex-start;
  }

  small {
    display: block;
    color: var(--muted);
  }

  label > span {
    display: block;
    margin-bottom: 0.3rem;
  }

  .pair {
    display: grid;
    grid-template-columns: 1fr 1fr;
    gap: 1rem;
  }

  a {
    color: var(--accent);
    font-weight: 600;
  }
</style>
