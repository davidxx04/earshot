<script lang="ts">
  import Icon from '../../lib/Icon.svelte';
  import { pictureUrl } from '../../lib/library';

  let { image, size = 3 }: { image: string | null; size?: number } = $props();

  let failed = $state(false);
  const url = $derived(failed ? null : pictureUrl(image));
</script>

<div class="picture" style:--size="{size}rem">
  {#if url}
    <img src={url} alt="" loading="lazy" onerror={() => (failed = true)} />
  {:else}
    <Icon name="note" size={size * 7} />
  {/if}
</div>

<style>
  .picture {
    width: var(--size);
    height: var(--size);
    flex: none;
    display: grid;
    place-items: center;
    border-radius: calc(var(--size) / 7);
    overflow: hidden;
    background: var(--surface);
    color: var(--muted);
  }

  img {
    width: 100%;
    height: 100%;
    object-fit: cover;
  }
</style>
