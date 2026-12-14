<script lang="ts">
  import { onMount } from 'svelte';
  import { installer } from './installer.svelte';
  import { app } from './store.svelte';
  import InstallScreen from './components/InstallScreen.svelte';
  import Offline from './components/Offline.svelte';
  import Pairing from './components/Pairing.svelte';
  import Player from './components/Player.svelte';
  import Toast from './components/Toast.svelte';
  import Library from './library/Library.svelte';
  import TailscaleHelp from './help/TailscaleHelp.svelte';
  import SongMenu from './library/SongMenu.svelte';
  import RemoteView from './remote/RemoteView.svelte';

  let audio: HTMLAudioElement;

  onMount(() => void app.boot(audio));

  // The bar of the phone takes the same color as the top of the screen.
  $effect(() => {
    document.querySelector('meta[name="theme-color"]')?.setAttribute('content', app.remoteOpen ? '#000000' : app.palette.background);
  });
</script>

<audio bind:this={audio} preload="none"></audio>

<main
  style:--background={app.palette.background}
  style:--glow={app.palette.glow}
  style:--accent={app.palette.accent}
  style:--on-accent={app.palette.onAccent}
  style:--highlight={app.palette.highlight}
>
  {#if installer.step !== 'app'}
    <InstallScreen />
  {:else if app.screen === 'player'}
    <Player />
    {#if app.library}
      <Library view={app.library} />
    {/if}
    {#if app.remoteOpen}
      <RemoteView />
    {/if}
    {#if app.songMenu}
      {#key app.songMenu}
        <SongMenu menu={app.songMenu} />
      {/key}
    {/if}
    <Toast raised={app.library !== null && app.media?.title !== undefined} />
  {:else if app.screen === 'pairing'}
    <Pairing />
  {:else if app.screen === 'offline'}
    <Offline />
  {:else}
    <div class="loading" aria-busy="true"><span></span><span></span><span></span></div>
  {/if}
  {#if app.helpOpen}
    <TailscaleHelp />
  {/if}
</main>

<style>
  main {
    position: relative;
    height: 100%;
    /* The light of the cover at the top, sinking into its darkest color. */
    background: linear-gradient(to bottom, var(--glow) 30%, var(--background) 88%);
    transition:
      --background 0.9s ease,
      --glow 0.9s ease,
      --accent 0.9s ease;
  }

  .loading {
    height: 100%;
    display: flex;
    align-items: center;
    justify-content: center;
    gap: 0.6rem;
  }

  .loading span {
    width: 0.5rem;
    height: 2.2rem;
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
</style>
