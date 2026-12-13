<script lang="ts">
  import { untrack } from 'svelte';
  import { credits } from '../../lib/credits';
  import Icon from '../../lib/Icon.svelte';
  import { t } from '../../lib/i18n';
  import { addToList, getLists, LibraryError, nowPlaying, queue, setLiked } from '../../lib/library';
  import type { LibraryList, LibraryTrack } from '../../lib/types';
  import { app, type SongMenu } from '../store.svelte';
  import Picture from './Picture.svelte';

  let { menu }: { menu: SongMenu } = $props();

  let dialog: HTMLDialogElement;
  let track = $state<LibraryTrack | null>(untrack(() => menu.track));
  /** The second step: the lists a song can be added to. */
  let lists = $state<LibraryList[] | null>(null);
  let choosing = $state(false);
  let busy = $state(false);

  const liked = $derived(menu.current ? app.liked : (track?.liked ?? false));

  $effect(() => {
    dialog.showModal();
    if (!track) {
      void loadCurrent();
    }
  });

  async function loadCurrent(): Promise<void> {
    try {
      track = await nowPlaying();
      if (!track) {
        app.closeSongMenu();
      }
    } catch (error) {
      fail(error);
    }
  }

  function fail(error: unknown): void {
    app.closeSongMenu();
    app.showToast(error instanceof LibraryError && error.problem === 'unavailable' ? t('libraryUnavailable') : t('libraryFailed'));
  }

  /** Runs an action on the song, then closes the menu and says how it went. */
  async function act(action: () => Promise<string | null>): Promise<void> {
    if (busy) {
      return;
    }
    busy = true;
    try {
      const done = await action();
      app.closeSongMenu();
      if (done) {
        app.showToast(done);
      }
    } catch (error) {
      fail(error);
    } finally {
      busy = false;
    }
  }

  async function chooseList(): Promise<void> {
    choosing = true;
    if (!lists) {
      try {
        lists = (await getLists()).filter((list) => list.editable !== false);
      } catch (error) {
        fail(error);
      }
    }
  }

  function toggleLike(song: LibraryTrack): Promise<string | null> {
    if (menu.current) {
      // The heart of the player screen: the same as tapping it there.
      app.toggleLike();
      return Promise.resolve(null);
    }
    const wanted = !song.liked;
    song.liked = wanted;
    return setLiked(song.id, wanted).then(
      (now) => {
        song.liked = now;
        return null;
      },
      (error: unknown) => {
        song.liked = !wanted;
        throw error;
      },
    );
  }
</script>

<dialog
  bind:this={dialog}
  aria-label={t('songMenu', track?.title ?? '')}
  data-testid="song-menu"
  onclose={() => app.closeSongMenu()}
  onclick={(event) => {
    if (event.target === dialog) {
      app.closeSongMenu();
    }
  }}
>
  <div class="sheet">
    <div class="song">
      {#if track}
        <Picture image={track.image} src={menu.current ? app.cover?.url : null} size={3.6} />
        <span class="text">
          <span class="title">{track.title}</span>
          <span class="credits">{credits(track.artist, track.album)}</span>
        </span>
      {:else}
        <div class="waiting" aria-busy="true"></div>
      {/if}
    </div>

    {#if !choosing}
      <div class="actions">
        <button disabled={!track || busy} data-testid="menu-add" onclick={chooseList}>
          <Icon name="addToList" />
          <span>{t('addToList')}</span>
        </button>
        <button disabled={!track || busy} data-testid="menu-queue" onclick={() => act(() => queue(track!.id).then(() => t('addedToQueue')))}>
          <Icon name="queue" />
          <span>{t('addToQueue')}</span>
        </button>
        <button disabled={!track || busy} class:on={liked} data-testid="menu-like" onclick={() => act(() => toggleLike(track!))}>
          <Icon name={liked ? 'heartFilled' : 'heart'} />
          <span>{liked ? t('removeLike') : t('saveLike')}</span>
        </button>
      </div>
    {:else}
      <div class="choose">
        <header>
          <button class="back" aria-label={t('back')} onclick={() => (choosing = false)}><Icon name="back" /></button>
          <h2>{t('chooseList')}</h2>
        </header>
        {#if lists}
          <ul>
            {#each lists as list (list.id)}
              <li>
                <button
                  data-testid="menu-list"
                  disabled={busy}
                  onclick={() => act(() => addToList(list.id, track!.id).then(() => t('addedToList', list.name)))}
                >
                  <Picture image={list.image} size={2.8} />
                  <span class="name">{list.name}</span>
                </button>
              </li>
            {/each}
          </ul>
          {#if lists.length === 0}<p class="empty">{t('noEditableLists')}</p>{/if}
        {:else}
          <div class="waiting" aria-busy="true"></div>
        {/if}
      </div>
    {/if}
  </div>
</dialog>

<style>
  dialog {
    width: 100%;
    max-width: 34rem;
    max-height: 80dvh;
    margin: auto auto 0;
    padding: 0;
    border: 0;
    border-top: 1px solid var(--line);
    background: var(--sheet);
    color: var(--text);
    overflow: auto;
    overscroll-behavior: contain;
  }

  dialog[open] {
    animation: rise 0.26s cubic-bezier(0.2, 0.9, 0.3, 1);
  }

  dialog::backdrop {
    background: rgb(0 0 0 / 0.55);
  }

  @keyframes rise {
    from {
      transform: translateY(30%);
      opacity: 0;
    }
  }

  .sheet {
    display: flex;
    flex-direction: column;
    gap: 0.8rem;
    padding: 1.25rem 1.25rem max(env(safe-area-inset-bottom), 1rem);
  }

  .song {
    display: flex;
    align-items: center;
    gap: 0.9rem;
    min-height: 3.6rem;
    padding: 0 0 1rem;
    border-bottom: 1px solid var(--line);
  }

  .text {
    min-width: 0;
    display: flex;
    flex-direction: column;
    gap: 0.1rem;
  }

  .title,
  .credits,
  .name {
    white-space: nowrap;
    overflow: hidden;
    text-overflow: ellipsis;
  }

  .title {
    font: 250 1.3rem/1.2 var(--title);
    font-stretch: var(--wide);
    letter-spacing: -0.02em;
  }

  .credits {
    color: var(--muted);
    font: 400 0.64rem/1.5 var(--label);
    letter-spacing: 0.08em;
    text-transform: uppercase;
  }

  .actions,
  ul {
    display: flex;
    flex-direction: column;
  }

  ul {
    list-style: none;
    margin: 0;
    padding: 0;
  }

  .actions button,
  li button {
    width: 100%;
    display: flex;
    align-items: center;
    gap: 1rem;
    min-height: 3.4rem;
    padding: 0.35rem 0;
    text-align: left;
    font: 350 1rem/1.25 var(--body);
    font-stretch: 112%;
  }

  .actions button:active,
  li button:active {
    background: var(--surface);
  }

  .actions .on {
    color: var(--accent);
  }

  header {
    display: flex;
    align-items: center;
    gap: 0.3rem;
  }

  .back {
    width: 2.8rem;
    height: 2.8rem;
    display: grid;
    place-items: center;
  }

  h2 {
    font: 200 1.5rem/1 var(--title);
    font-stretch: var(--wide);
    letter-spacing: -0.03em;
  }

  .empty {
    padding: 1.2rem 0.6rem;
    color: var(--muted);
  }

  .waiting {
    flex: 1;
    height: 3.2rem;
    background: var(--surface);
    animation: breathe 1.2s ease-in-out infinite;
  }

  @keyframes breathe {
    50% {
      opacity: 0.4;
    }
  }
</style>
