<script lang="ts">
  // The logo as the app icon shows it: dark metal swooshes on a white tile. One drawing for the icons and the pages.
  import drawing from '../../public/icons/icon.svg?raw';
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
