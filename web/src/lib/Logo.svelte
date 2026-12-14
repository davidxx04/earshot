<script lang="ts">
  // The swooshes of the app icon, without its tile: dark metal on a light page, light metal on a dark screen.
  // One drawing for the icons and the pages.
  import icon from '../../public/icons/icon.svg?raw';
  import { logoFor, type Ground } from './logo';

  let { on = 'dark' }: { on?: Ground } = $props();

  const drawing = $derived(logoFor(icon, on));
</script>

<div class="logo" role="img" aria-label="Earshot">{@html drawing}</div>

<style>
  .logo {
    display: block;
    line-height: 0;
  }

  .logo :global(svg) {
    width: 100%;
    height: auto;
  }
</style>
