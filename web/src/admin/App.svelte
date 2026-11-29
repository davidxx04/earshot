<script lang="ts">
  import { onMount } from 'svelte';
  import { call, readFragment, Unauthorized, type Status } from './api';
  import Devices from './pages/Devices.svelte';
  import Log from './pages/Log.svelte';
  import Overview from './pages/Overview.svelte';
  import Phone from './pages/Phone.svelte';
  import Settings from './pages/Settings.svelte';
  import Setup from './pages/Setup.svelte';
  import { t, type AdminKey } from './texts';

  const pages = ['overview', 'phone', 'setup', 'settings', 'devices', 'log'] as const;
  type Page = (typeof pages)[number];

  const REFRESH_MS = 3000;

  let page = $state<Page>('overview');
  let status = $state<Status | null>(null);
  let problem = $state<AdminKey | null>(null);

  async function refresh() {
    try {
      status = await call<Status>('GET', '/status');
      problem = null;
    } catch (error) {
      problem = error instanceof Unauthorized ? 'noToken' : 'unreachable';
    }
  }

  onMount(() => {
    const asked = readFragment();
    if (pages.includes(asked as Page)) {
      page = asked as Page;
    }
    void refresh();
    const timer = setInterval(() => void refresh(), REFRESH_MS);
    return () => clearInterval(timer);
  });
</script>

{#if problem}
  <main class="alone"><h1>Earshot</h1><p data-testid="problem">{t(problem)}</p></main>
{:else if status}
  <div class="layout">
    <nav>
      <strong>Earshot</strong>
      {#each pages as name (name)}
        <button class:on={page === name} aria-current={page === name ? 'page' : undefined} data-testid="nav-{name}" onclick={() => (page = name)}>
          {t(name)}
        </button>
      {/each}
      <small>{status.hostName}<br />{status.version}</small>
    </nav>
    <main>
      {#if status.safe}<p class="safe">{t('safeMode')}</p>{/if}
      {#if page === 'overview'}
        <Overview {status} {refresh} ongo={(next) => (page = next)} />
      {:else if page === 'phone'}
        <Phone {status} onsetup={() => (page = 'setup')} ondone={() => (page = 'overview')} />
      {:else if page === 'setup'}
        <Setup onfinish={() => (page = 'phone')} />
      {:else if page === 'settings'}
        <Settings {refresh} />
      {:else if page === 'devices'}
        <Devices />
      {:else}
        <Log />
      {/if}
    </main>
  </div>
{/if}

<style>
  .alone {
    max-width: 32rem;
    margin: 20vh auto;
    padding: 2rem;
    display: grid;
    gap: 1rem;
  }

  .layout {
    display: grid;
    grid-template-columns: 14rem 1fr;
    min-height: 100vh;
  }

  nav {
    position: sticky;
    top: 0;
    height: 100vh;
    display: flex;
    flex-direction: column;
    gap: 0.25rem;
    padding: 1.8rem 1rem;
    border-right: 1px solid var(--line);
  }

  nav strong {
    padding: 0 1rem 1.2rem;
    font: 800 2rem/1 var(--title);
    color: var(--accent);
  }

  nav button {
    background: none;
    text-align: left;
    color: var(--muted);
  }

  nav button.on {
    background: var(--panel);
    color: var(--text);
  }

  nav small {
    margin-top: auto;
    padding: 0 1rem;
    color: var(--muted);
    font: 400 0.7rem/1.6 var(--readout);
  }

  .layout main {
    padding: 2.4rem 3rem;
  }

  .safe {
    margin-bottom: 1.4rem;
    color: var(--warn);
  }

  @media (max-width: 720px) {
    .layout {
      grid-template-columns: 1fr;
    }

    nav {
      position: static;
      height: auto;
      flex-direction: row;
      flex-wrap: wrap;
      border: 0;
    }

    .layout main {
      padding: 1.2rem;
    }
  }
</style>
