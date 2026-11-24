<script lang="ts">
  import { app } from '../store.svelte';
</script>

<button class="remote" onclick={() => (app.remoteOpen = false)}>…</button>

<style>
  .remote {
    position: absolute;
    inset: 0;
    background: #000;
  }
</style>
