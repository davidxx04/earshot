<script lang="ts">
  import { app } from '../store.svelte';

  /** Above the bar of what sounds, when the library is open. */
  let { raised = false }: { raised?: boolean } = $props();
</script>

{#if app.toast}
  <p class="toast" class:raised role="status" data-testid="toast">{app.toast}</p>
{/if}

<style>
  .toast {
    position: fixed;
    z-index: 20;
    left: 50%;
    bottom: max(env(safe-area-inset-bottom), 1.2rem);
    transform: translateX(-50%);
    width: max-content;
    max-width: calc(100% - 2rem);
    padding: 0.7rem 1.1rem;
    border-radius: 1rem;
    background: var(--text);
    color: var(--background);
    font-weight: 600;
    box-shadow: 0 6px 24px rgb(0 0 0 / 0.35);
    animation: rise 0.25s ease both;
  }

  .raised {
    bottom: calc(max(env(safe-area-inset-bottom), 0.5rem) + 4.6rem);
  }

  @keyframes rise {
    from {
      opacity: 0;
      transform: translate(-50%, 0.6rem);
    }
  }
</style>
