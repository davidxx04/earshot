<script lang="ts">
  import { t } from '../../lib/i18n';
  import { formatTime } from '../../lib/time';

  interface Props {
    position: number;
    duration: number;
    seekable: boolean;
    onseek: (seconds: number) => void;
  }

  let { position, duration, seekable, onseek }: Props = $props();

  /** Where the finger is while dragging. */
  let dragging = $state<number | null>(null);
  const shown = $derived(dragging ?? position);
</script>

<div class="progress" data-testid="progress">
  <input
    type="range"
    min="0"
    max={duration}
    step="1"
    value={shown}
    disabled={!seekable}
    aria-label={t('seek')}
    aria-valuetext={formatTime(shown)}
    style:--fill="{(shown / duration) * 100}%"
    oninput={(event) => (dragging = event.currentTarget.valueAsNumber)}
    onchange={(event) => {
      onseek(event.currentTarget.valueAsNumber);
      // Keeps the finger's position until the PC answers.
      setTimeout(() => (dragging = null), 600);
    }}
  />
  <div class="times">
    <span>{formatTime(shown)}</span>
    <span>{formatTime(duration)}</span>
  </div>
</div>

<style>
  .times {
    display: flex;
    justify-content: space-between;
    margin-top: -0.35rem;
    color: var(--muted);
    font-size: 0.78rem;
    font-weight: 500;
  }

  input {
    appearance: none;
    display: block;
    width: 100%;
    height: 1.9rem;
    margin: 0;
    background: none;
    touch-action: none;
  }

  input:disabled {
    opacity: 1;
  }

  input::-webkit-slider-runnable-track {
    height: 5px;
    border-radius: 3px;
    background: linear-gradient(to right, var(--accent) var(--fill), var(--line) var(--fill));
  }

  input::-webkit-slider-thumb {
    appearance: none;
    width: 16px;
    height: 16px;
    margin-top: -5.5px;
    border-radius: 50%;
    background: var(--accent);
  }

  input:disabled::-webkit-slider-thumb {
    visibility: hidden;
  }
</style>
