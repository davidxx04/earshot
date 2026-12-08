<script lang="ts">
  import { tick, untrack } from 'svelte';
  import Icon from '../../lib/Icon.svelte';
  import { t } from '../../lib/i18n';
  import { getLists, getTracks, LibraryError, queue, search, setLiked, type LibraryProblem } from '../../lib/library';
  import type { LibraryList, LibraryTrack } from '../../lib/types';
  import { app, type LibraryView } from '../store.svelte';
  import Picture from './Picture.svelte';
  import TrackRow from './TrackRow.svelte';

  let { view }: { view: LibraryView } = $props();

  /** Starts loading the next page this far before the end of the list. */
  const AHEAD_PX = 800;
  const SEARCH_DELAY_MS = 350;

  let lists = $state<LibraryList[] | null>(null);
  let tracks = $state<LibraryTrack[]>([]);
  let total = $state<number | null>(null);
  let loading = $state(false);
  let problem = $state<LibraryProblem | null>(null);
  let query = $state('');
  /** The search whose results are shown. */
  let searched = $state('');
  let toast = $state<string | null>(null);

  let scroller = $state<HTMLElement>();
  let input = $state<HTMLInputElement>();
  let end = $state<HTMLElement>();
  /** Answers that arrive after the view changed are thrown away. */
  let generation = 0;
  let searchTimer: ReturnType<typeof setTimeout> | undefined;
  let searching: AbortController | null = null;
  let toastTimer: ReturnType<typeof setTimeout> | undefined;

  $effect(() => {
    const current = view;
    untrack(() => void open(current));
  });

  async function open(current: LibraryView): Promise<void> {
    generation++;
    lists = null;
    tracks = [];
    total = null;
    problem = null;
    searched = '';
    loading = false;
    if (scroller) {
      scroller.scrollTop = 0;
    }
    if (current.kind === 'lists') {
      await loadLists();
    } else if (current.kind === 'list') {
      await loadMore();
    } else {
      await tick();
      input?.focus();
      if (query.trim()) {
        void runSearch();
      }
    }
  }

  async function loadLists(): Promise<void> {
    const mine = generation;
    loading = true;
    try {
      const answer = await getLists();
      if (mine === generation) {
        lists = answer;
      }
    } catch (error) {
      if (mine === generation) {
        problem = problemOf(error);
      }
    } finally {
      if (mine === generation) {
        loading = false;
      }
    }
  }

  async function loadMore(): Promise<void> {
    if (view.kind !== 'list' || loading || problem || (total !== null && tracks.length >= total)) {
      return;
    }
    const mine = generation;
    loading = true;
    try {
      const page = await getTracks(view.list.id, tracks.length);
      if (mine !== generation) {
        return;
      }
      tracks.push(...page.items);
      // A page with nothing new is the end, whatever the total said.
      total = page.items.length === 0 ? tracks.length : (page.total ?? tracks.length);
    } catch (error) {
      if (mine === generation) {
        problem = problemOf(error);
      }
    } finally {
      if (mine === generation) {
        loading = false;
      }
    }
    await tick();
    if (mine === generation && isNearEnd()) {
      void loadMore();
    }
  }

  function isNearEnd(): boolean {
    return end !== undefined && end.getBoundingClientRect().top < innerHeight + AHEAD_PX;
  }

  function onQuery(): void {
    clearTimeout(searchTimer);
    if (!query.trim()) {
      searching?.abort();
      tracks = [];
      searched = '';
      loading = false;
      return;
    }
    searchTimer = setTimeout(() => void runSearch(), SEARCH_DELAY_MS);
  }

  async function runSearch(): Promise<void> {
    clearTimeout(searchTimer);
    const text = query.trim();
    if (!text || text === searched) {
      return;
    }
    searching?.abort();
    const mine = new AbortController();
    searching = mine;
    loading = true;
    problem = null;
    try {
      const page = await search(text, mine.signal);
      tracks = page.items;
      searched = text;
      if (scroller) {
        scroller.scrollTop = 0;
      }
    } catch (error) {
      if (!mine.signal.aborted) {
        problem = problemOf(error);
      }
    } finally {
      if (searching === mine) {
        loading = false;
      }
    }
  }

  function retry(): void {
    if (view.kind === 'search') {
      searched = '';
      problem = null;
      void runSearch();
    } else if (view.kind === 'lists') {
      void open(view);
    } else {
      problem = null;
      void loadMore();
    }
  }

  function playTrack(track: LibraryTrack): void {
    run(app.playFromLibrary(view.kind === 'list' ? view.list.id : null, track.id));
  }

  function playAll(): void {
    if (view.kind === 'list') {
      run(app.playFromLibrary(view.list.id, null));
    }
  }

  async function toggleLike(track: LibraryTrack): Promise<void> {
    const wanted = !track.liked;
    track.liked = wanted;
    try {
      track.liked = await setLiked(track.id, wanted);
    } catch {
      track.liked = !wanted;
      show(t('likeFailed'));
    }
  }

  function addToQueue(track: LibraryTrack): void {
    run(
      queue(track.id).then(() => show(t('addedToQueue'))),
    );
  }

  /** Errors of an action are shown for a moment. Errors of loading stay on the screen, with a button to try again. */
  function run(action: Promise<unknown>): void {
    action.catch((error: unknown) => show(problemOf(error) === 'unavailable' ? t('libraryUnavailable') : t('libraryFailed')));
  }

  function show(text: string): void {
    toast = text;
    clearTimeout(toastTimer);
    toastTimer = setTimeout(() => (toast = null), 2200);
  }

  function problemOf(error: unknown): LibraryProblem {
    return error instanceof LibraryError ? error.problem : 'failed';
  }

  function isCurrent(track: LibraryTrack): boolean {
    const media = app.media;
    return media?.title === track.title && (!media.artist || !track.artist || media.artist === track.artist);
  }
</script>

<div class="library" data-testid="library">
  <header>
    <button class="back" aria-label={t('back')} onclick={() => app.closeLibrary()}><Icon name="back" size={28} /></button>
    {#if view.kind === 'search'}
      <form
        class="search"
        role="search"
        onsubmit={(event) => {
          event.preventDefault();
          input?.blur();
          void runSearch();
        }}
      >
        <Icon name="search" size={20} />
        <input
          bind:this={input}
          bind:value={query}
          oninput={onQuery}
          type="search"
          enterkeyhint="search"
          autocomplete="off"
          placeholder={t('searchPlaceholder')}
          aria-label={t('search')}
          data-testid="search-input"
        />
      </form>
    {:else}
      <h1>{view.kind === 'lists' ? t('lists') : view.list.name}</h1>
    {/if}
  </header>

  <div class="content" bind:this={scroller} onscroll={() => isNearEnd() && void loadMore()}>
    {#if view.kind === 'list'}
      <div class="hero">
        <Picture image={view.list.image} size={6.5} />
        <div class="about">
          {#if (total ?? view.list.count) !== null}
            <p class="count">{t('songs', total ?? view.list.count ?? 0)}</p>
          {/if}
          <button class="play-all" data-testid="play-all" onclick={playAll}>
            <Icon name="play" size={22} />
            <span>{t('playAll')}</span>
          </button>
        </div>
      </div>
    {/if}

    {#if view.kind === 'lists'}
      {#if lists}
        <ul>
          {#each lists as list (list.id)}
            <li>
              <button class="list" data-testid="list" onclick={() => app.openLibrary({ kind: 'list', list })}>
                <Picture image={list.image} size={3.4} />
                <span class="text">
                  <span class="name">{list.name}</span>
                  {#if list.count !== null}<span class="credits">{t('songs', list.count)}</span>{/if}
                </span>
              </button>
            </li>
          {/each}
        </ul>
        {#if lists.length === 0}<p class="empty">{t('noLists')}</p>{/if}
      {/if}
    {:else}
      <ul>
        {#each tracks as track, index (`${index}:${track.id}`)}
          <TrackRow
            {track}
            current={isCurrent(track)}
            onplay={() => playTrack(track)}
            onlike={() => void toggleLike(track)}
            onqueue={() => addToQueue(track)}
          />
        {/each}
      </ul>
      {#if view.kind === 'search' && searched && tracks.length === 0 && !loading && !problem}
        <p class="empty">{t('noResults')}</p>
      {/if}
      <div bind:this={end}></div>
    {/if}

    {#if loading}
      <div class="loading" aria-busy="true"><span></span><span></span><span></span></div>
    {/if}
    {#if problem}
      <div class="problem" role="alert">
        <p>{problem === 'unavailable' ? t('libraryUnavailable') : t('libraryFailed')}</p>
        <button onclick={retry}>{t('retry')}</button>
      </div>
    {/if}
  </div>

  {#if toast}
    <p class="toast" role="status" data-testid="toast">{toast}</p>
  {/if}
</div>

<style>
  .library {
    position: fixed;
    inset: 0;
    z-index: 5;
    display: flex;
    flex-direction: column;
    background: linear-gradient(to bottom, var(--glow), var(--background) 18rem);
  }

  header {
    display: flex;
    align-items: center;
    gap: 0.35rem;
    padding: max(env(safe-area-inset-top), 0.6rem) 1rem 0.5rem 0.4rem;
  }

  .back {
    width: 3rem;
    height: 3rem;
    flex: none;
    display: grid;
    place-items: center;
    border-radius: 1rem;
  }

  .back:active {
    background: var(--surface);
  }

  h1 {
    min-width: 0;
    font: 800 2.1rem/1 var(--title);
    white-space: nowrap;
    overflow: hidden;
    text-overflow: ellipsis;
  }

  .search {
    flex: 1;
    min-width: 0;
    display: flex;
    align-items: center;
    gap: 0.5rem;
    height: 2.9rem;
    padding: 0 0.9rem;
    border-radius: 1rem;
    background: var(--surface);
    color: var(--muted);
  }

  .search input {
    flex: 1;
    min-width: 0;
    border: 0;
    outline: none;
    background: none;
    color: var(--text);
    font-size: 1.05rem;
  }

  .content {
    flex: 1;
    overflow-y: auto;
    overscroll-behavior: contain;
    padding: 0.25rem 0.6rem max(env(safe-area-inset-bottom), 1.5rem);
  }

  ul {
    list-style: none;
    margin: 0;
    padding: 0;
    display: flex;
    flex-direction: column;
    gap: 0.1rem;
  }

  .list {
    width: 100%;
    display: flex;
    align-items: center;
    gap: 0.9rem;
    padding: 0.45rem 0.5rem;
    border-radius: 0.9rem;
    text-align: left;
  }

  .list:active {
    background: var(--surface);
  }

  .text {
    min-width: 0;
    display: flex;
    flex-direction: column;
    gap: 0.15rem;
  }

  .name,
  .credits {
    white-space: nowrap;
    overflow: hidden;
    text-overflow: ellipsis;
  }

  .name {
    font-weight: 600;
    font-size: 1.05rem;
  }

  .credits,
  .count,
  .empty {
    color: var(--muted);
  }

  .credits {
    font-size: 0.88rem;
  }

  .hero {
    display: flex;
    align-items: flex-end;
    gap: 1rem;
    padding: 0.4rem 0.5rem 1.1rem;
  }

  .about {
    display: flex;
    flex-direction: column;
    align-items: flex-start;
    gap: 0.7rem;
  }

  .play-all {
    display: flex;
    align-items: center;
    gap: 0.5rem;
    height: 3rem;
    padding: 0 1.3rem 0 1rem;
    border-radius: 1.5rem;
    background: var(--accent);
    color: var(--on-accent);
    font: 750 1.25rem/1 var(--title);
    letter-spacing: 0.01em;
  }

  .play-all:active {
    transform: scale(0.96);
  }

  .empty,
  .problem {
    padding: 2rem 1rem;
    text-align: center;
  }

  .problem {
    display: flex;
    flex-direction: column;
    align-items: center;
    gap: 1rem;
  }

  .problem button {
    padding: 0.7rem 1.4rem;
    border-radius: 1rem;
    background: var(--surface);
    font-weight: 600;
  }

  .loading {
    display: flex;
    justify-content: center;
    gap: 0.45rem;
    padding: 1.5rem;
  }

  .loading span {
    width: 0.4rem;
    height: 1.6rem;
    border-radius: 1rem;
    background: var(--accent);
    animation: beat 1s ease-in-out infinite;
  }

  .loading span:nth-child(2) {
    animation-delay: 0.15s;
  }

  .loading span:nth-child(3) {
    animation-delay: 0.3s;
  }

  @keyframes beat {
    0%,
    100% {
      transform: scaleY(0.35);
    }
    50% {
      transform: scaleY(1);
    }
  }

  .toast {
    position: absolute;
    left: 50%;
    bottom: max(env(safe-area-inset-bottom), 1.2rem);
    transform: translateX(-50%);
    max-width: calc(100% - 2rem);
    padding: 0.7rem 1.1rem;
    border-radius: 1rem;
    background: var(--text);
    color: var(--background);
    font-weight: 600;
    box-shadow: 0 6px 24px rgb(0 0 0 / 0.35);
    animation: rise 0.25s ease both;
  }

  @keyframes rise {
    from {
      opacity: 0;
      transform: translate(-50%, 0.6rem);
    }
  }
</style>
