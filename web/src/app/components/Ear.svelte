<script lang="ts">
  // The mark of Earshot, for the screens without a cover.
</script>

<svg viewBox="96 60 320 390" aria-hidden="true">
  <path d="M150 300V214a106 106 0 0 1 212 0c0 62-58 76-70 128-9 40-38 62-74 62" />
  <path class="inner" d="M216 222a40 40 0 0 1 80 0c0 28-30 36-36 66" />
  <circle cx="150" cy="396" r="25" />
</svg>

<style>
  svg {
    display: block;
    fill: var(--accent);
  }

  path {
    fill: none;
    stroke: var(--accent);
    stroke-width: 42;
    stroke-linecap: round;
  }

  .inner {
    stroke-width: 32;
    opacity: 0.6;
  }
</style>
