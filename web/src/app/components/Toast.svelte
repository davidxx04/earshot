<script lang="ts">
  import { app } from '../store.svelte';

  /** Above the bar of what sounds, when the library is open. */
  let { raised = false }: { raised?: boolean } = $props();
</script>

{#if app.toast}
  {#key app.toastCount}
    <p class="toast" class:raised role="status" data-testid="toast">{app.toast}</p>
  {/key}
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
    padding: 0.85rem 1.1rem;
    background: var(--text);
    color: var(--background);
    font: 350 0.85rem/1.4 var(--body);
    font-stretch: var(--text-width);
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
