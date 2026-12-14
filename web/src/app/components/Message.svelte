<script lang="ts">
  import type { Snippet } from 'svelte';
  import Logo from '../../lib/Logo.svelte';

  let { title, text, children }: { title: string; text: string; children: Snippet } = $props();
</script>

<div class="message">
  <div class="mark"><Logo /></div>
  <h1>{title}</h1>
  <p>{text}</p>
  {@render children()}
</div>

<style>
  .message {
    height: 100%;
    max-width: 30rem;
    margin: 0 auto;
    padding: 2rem 1.5rem max(env(safe-area-inset-bottom), 2rem);
    display: flex;
    flex-direction: column;
    justify-content: flex-end;
    gap: 1.1rem;
  }

  .mark {
    width: 6rem;
    margin-bottom: auto;
  }

  h1 {
    font: 200 clamp(2.4rem, 11vw, 3.6rem) / 1 var(--title);
    font-stretch: var(--wide);
    letter-spacing: -0.035em;
    text-wrap: balance;
  }

  p {
    color: var(--muted);
    text-wrap: pretty;
  }
</style>
