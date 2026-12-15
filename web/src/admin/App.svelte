<script lang="ts">
  import { onMount } from 'svelte';
  import Logo from '../lib/Logo.svelte';
  import { call, readFragment, Unauthorized, type Status } from './api';
  import Overview from './pages/Overview.svelte';
  import Phone from './pages/Phone.svelte';
  import Settings from './pages/Settings.svelte';
  import Setup from './pages/Setup.svelte';
  import { t, type AdminKey } from './texts';

  const pages = ['overview', 'phone', 'setup', 'settings'] as const;
  type Page = (typeof pages)[number];

  /** The tabs of the installer, in order: this PC, then the phone, then the overview. The settings open from the overview. */
  const tabs = ['setup', 'phone', 'overview'] as const satisfies readonly Page[];
  type Tab = (typeof tabs)[number];
  const labels: Record<Tab, AdminKey> = { setup: 'navSetup', phone: 'navPhone', overview: 'overview' };

  const REFRESH_MS = 3000;

  let page = $state<Page>('overview');
  let status = $state<Status | null>(null);
  let problem = $state<AdminKey | null>(null);

  const tab = $derived<Tab>(page === 'settings' ? 'overview' : page);

  /** A step is done when what it sets up works: remote access for this PC, a paired phone for the phone. With both, all is set. */
  const done = $derived.by((): Record<Tab, boolean> => {
    const setup = status !== null && status.tailscale.route !== null;
    const phone = (status?.devices ?? 0) > 0;
    return { setup, phone, overview: setup && phone };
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
    let timer: ReturnType<typeof setInterval> | undefined;
    void readFragment().then((asked) => {
      if (pages.includes(asked as Page)) {
        page = asked as Page;
      }
      void refresh();
      timer = setInterval(() => void refresh(), REFRESH_MS);
    });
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
  <!-- The whole browser window is the window of Earshot: a bar with the name and the steps, the page, and its bar below. -->
  <div class="app">
    <header>
      <div class="brand"><span class="mark"><Logo /></span><span>Earshot</span></div>
      <nav>
        {#each tabs as name, index (name)}
          {#if index > 0}<span class="link" aria-hidden="true"></span>{/if}
          <button
            class:on={tab === name}
            class:done={done[name]}
            aria-current={tab === name ? 'step' : undefined}
            data-testid="nav-{name}"
            onclick={() => (page = name)}
          >
            <span class="state" aria-hidden="true">
              {#if done[name]}<svg viewBox="0 0 16 16"><path d="M4 8.4 6.8 11 12 5.4" /></svg>{/if}
            </span>
            {t(labels[name])}
          </button>
        {/each}
      </nav>
      <div class="machine"><span>{status.hostName}</span><span>{status.version}</span></div>
    </header>

    <main>
      <div class="content">
        {#if status.safe}<p class="safe">{t('safeMode')}</p>{/if}
        {#if page === 'overview'}
          <Overview {status} {refresh} ongo={(next) => (page = next)} />
        {:else if page === 'phone'}
          <Phone {status} onsetup={() => (page = 'setup')} ondone={() => (page = 'overview')} />
        {:else if page === 'setup'}
          <Setup onfinish={() => (page = 'phone')} />
        {:else}
          <Settings {refresh} onback={() => (page = 'overview')} />
        {/if}
      </div>
    </main>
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
    color: var(--muted);
  }

  .app {
    height: 100vh;
    display: grid;
    grid-template-rows: auto 1fr;
  }

  header {
    display: grid;
    grid-template-columns: 1fr auto 1fr;
    align-items: center;
    gap: 1rem;
    min-height: 4.2rem;
    padding: 0 1.5rem;
    border-bottom: 1px solid var(--line);
  }

  .brand {
    display: flex;
    align-items: center;
    gap: 0.55rem;
    font-size: 1.1rem;
    font-weight: 500;
    letter-spacing: -0.02em;
  }

  .brand .mark {
    width: 2rem;
  }

  .machine {
    justify-self: end;
    display: flex;
    gap: 1.2rem;
    color: var(--muted);
    font-size: 0.8rem;
  }

  nav {
    display: flex;
    align-items: center;
    gap: 0.4rem;
    overflow-x: auto;
  }

  nav button {
    height: 2.4rem;
    padding: 0 1rem 0 0.7rem;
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

  /* The short line between two steps. */
  .link {
    width: 1.4rem;
    height: 1px;
    flex: none;
    background: var(--line);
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

  .on .state {
    box-shadow: inset 0 0 0 1.5px var(--accent);
  }

  .done .state {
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

  /* Scrolls; the page in it keeps a width that reads well, even in a big window. */
  main {
    overflow-y: auto;
    overflow-x: hidden;
    display: flex;
    flex-direction: column;
  }

  .content {
    flex: 1;
    width: min(60rem, 100%);
    margin: 0 auto;
    padding: 2.6rem 2.75rem 0;
    display: flex;
    flex-direction: column;
  }

  .content > :global(.page) {
    flex: 1;
  }

  .safe {
    margin-bottom: 1.4rem;
    color: var(--warn);
  }

  @media (max-width: 860px) {
    header {
      grid-template-columns: 1fr auto;
      padding: 0.6rem 1rem;
    }

    nav {
      grid-column: 1 / -1;
      grid-row: 2;
    }

    .link {
      display: none;
    }

    .content {
      padding: 1.6rem 1.4rem 0;
    }
  }
</style>
