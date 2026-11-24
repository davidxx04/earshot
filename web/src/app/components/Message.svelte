<script lang="ts">
  import type { Snippet } from 'svelte';

  let { title, text, children }: { title: string; text: string; children: Snippet } = $props();
</script>

<div class="message">
  <svg viewBox="0 0 120 96" aria-hidden="true">
    <path d="M36 84a24 24 0 0 1 48 0M18 84a42 42 0 0 1 84 0M0 84a60 60 0 0 1 120 0" />
    <circle cx="60" cy="84" r="8" />
  </svg>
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

  svg {
    width: 7.5rem;
    margin-bottom: auto;
    fill: var(--accent);
  }

  path {
    fill: none;
    stroke: var(--accent);
    stroke-width: 7;
    stroke-linecap: round;
    stroke-dasharray: 1 0;
    opacity: 0.55;
  }

  h1 {
    font: 800 clamp(2.8rem, 14vw, 4rem) / 0.92 var(--title);
    text-wrap: balance;
  }

  p {
    color: var(--muted);
    text-wrap: pretty;
  }
</style>
