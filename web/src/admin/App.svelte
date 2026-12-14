<script lang="ts">
  import { onMount } from 'svelte';
  import Logo from '../lib/Logo.svelte';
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

  /** The way to get going, in order, as an installer shows it. The rest are places to look at and change things. */
  const steps = ['setup', 'phone'] as const satisfies readonly Page[];
  const places = ['overview', 'settings', 'devices', 'log'] as const satisfies readonly Page[];

  const REFRESH_MS = 3000;

  let page = $state<Page>('overview');
  let status = $state<Status | null>(null);
  let problem = $state<AdminKey | null>(null);

  /** A step is done when what it sets up works: remote access for this PC, a paired phone for the phone. */
  const done = $derived<Record<(typeof steps)[number], boolean>>({
    setup: status !== null && status.tailscale.route !== null,
    phone: (status?.devices ?? 0) > 0,
  });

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
  <main class="alone">
    <div class="mark"><Logo /></div>
    <h1>Earshot</h1>
    <p data-testid="problem">{t(problem)}</p>
  </main>
{:else if status}
  <div class="frame">
    <header>
      <div class="brand"><span class="mark"><Logo /></span><span>Earshot</span></div>
      <div class="machine"><span>{status.hostName}</span><span>{status.version}</span></div>
    </header>

    <div class="window">
      <nav>
        <p class="group-name">{t('getGoing')}</p>
        {#each steps as name (name)}
          <button
            class="step"
            class:on={page === name}
            class:done={done[name]}
            aria-current={page === name ? 'step' : undefined}
            data-testid="nav-{name}"
            onclick={() => (page = name)}
          >
            <span class="state" aria-hidden="true">
              {#if done[name]}<svg viewBox="0 0 16 16"><path d="M4 8.4 6.8 11 12 5.4" /></svg>{/if}
            </span>
            {t(name === 'setup' ? 'navSetup' : 'navPhone')}
          </button>
        {/each}
        <p class="group-name">{t('manage')}</p>
        {#each places as name (name)}
          <button class:on={page === name} aria-current={page === name ? 'page' : undefined} data-testid="nav-{name}" onclick={() => (page = name)}>
            {t(name)}
          </button>
        {/each}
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
  </div>
{/if}

<style>
  .alone {
    max-width: 30rem;
    margin: 18vh auto;
    padding: 2rem;
    display: grid;
    justify-items: start;
    gap: 1.2rem;
  }

  .alone .mark {
    width: 4.5rem;
  }

  .alone p {
    color: var(--page-muted);
  }

  .frame {
    min-height: 100vh;
    padding: 1.5rem 2rem 2rem;
    display: grid;
    grid-template-rows: auto 1fr;
    gap: 1.5rem;
  }

  header {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 1rem;
  }

  .brand {
    display: flex;
    align-items: center;
    gap: 0.75rem;
    font-size: 1.15rem;
    font-weight: 500;
    letter-spacing: -0.02em;
  }

  .brand .mark {
    width: 2.4rem;
    border-radius: 0.55rem;
    box-shadow: 0 0 0 1px rgb(14 15 17 / 0.08);
  }

  .machine {
    display: flex;
    gap: 1.2rem;
    color: var(--page-muted);
    font-size: 0.8rem;
  }

  /* The installer: one dark window, the steps and places on the left. */
  .window {
    width: min(70rem, 100%);
    height: min(46rem, calc(100vh - 7rem));
    min-height: 34rem;
    margin: 0 auto;
    display: grid;
    grid-template-columns: 15.5rem 1fr;
    border-radius: 1.5rem;
    background: var(--background);
    color: var(--text);
    overflow: hidden;
  }

  nav {
    display: flex;
    flex-direction: column;
    gap: 0.15rem;
    padding: 1.6rem 1rem;
    border-right: 1px solid var(--line);
    overflow-y: auto;
  }

  .group-name {
    padding: 0 0.8rem 0.45rem;
    color: var(--muted);
    font-size: 0.78rem;
  }

  .group-name:not(:first-child) {
    margin-top: 1.6rem;
  }

  nav button {
    justify-content: flex-start;
    height: 2.5rem;
    padding: 0 0.8rem;
    border-radius: 0.7rem;
    background: none;
    color: var(--muted);
    font-weight: 450;
  }

  nav button:hover:not(:disabled) {
    background: rgb(255 255 255 / 0.05);
    color: var(--text);
  }

  nav button.on {
    background: var(--raised);
    color: var(--text);
  }

  .state {
    width: 1.25rem;
    height: 1.25rem;
    flex: none;
    display: grid;
    place-items: center;
    border-radius: 50%;
    box-shadow: inset 0 0 0 1.5px var(--muted);
  }

  .step.on .state {
    box-shadow: inset 0 0 0 1.5px var(--accent);
  }

  .step.done .state {
    background: var(--accent);
    box-shadow: none;
  }

  .state svg {
    width: 0.9rem;
    fill: none;
    stroke: var(--on-button);
    stroke-width: 1.8;
    stroke-linecap: round;
    stroke-linejoin: round;
  }

  main {
    position: relative;
    padding: 2.6rem 2.75rem 0;
    overflow-y: auto;
    display: flex;
    flex-direction: column;
  }

  main > :global(.page) {
    flex: 1;
  }

  .safe {
    margin-bottom: 1.4rem;
    color: var(--warn);
  }

  @media (max-width: 760px) {
    .frame {
      padding: 1rem;
    }

    .window {
      height: auto;
      min-height: 0;
      grid-template-columns: 1fr;
    }

    nav {
      flex-direction: row;
      flex-wrap: wrap;
      border-right: 0;
      border-bottom: 1px solid var(--line);
    }

    .group-name {
      display: none;
    }

    main {
      padding: 1.6rem 1.4rem 0;
    }
  }
</style>
