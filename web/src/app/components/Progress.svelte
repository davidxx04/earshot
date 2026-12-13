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

<!-- A hairline with the times at its ends and a playhead, not a ball. -->
<div class="progress" data-testid="progress">
  <span class="time">{formatTime(shown)}</span>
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
  <span class="time end">{formatTime(duration)}</span>
</div>

<style>
  .progress {
    display: flex;
    align-items: center;
    gap: 0.8rem;
  }

  .time {
    min-width: 2.6rem;
    color: var(--muted);
    font: 300 0.85rem/1.4 var(--body);
    font-stretch: var(--text-width);
    font-variant-numeric: tabular-nums;
  }

  .end {
    text-align: right;
  }

  input {
    appearance: none;
    flex: 1;
    min-width: 0;
    height: 2.6rem;
    margin: 0;
    background: none;
    touch-action: none;
  }

  input:disabled {
    opacity: 1;
  }

  input::-webkit-slider-runnable-track {
    height: 3px;
    border-radius: 2px;
    background: linear-gradient(to right, var(--accent) var(--fill), var(--line) var(--fill));
  }

  input::-webkit-slider-thumb {
    appearance: none;
    width: 13px;
    height: 13px;
    margin-top: -5px;
    border-radius: 50%;
    background: var(--accent);
  }

  input:disabled::-webkit-slider-thumb {
    visibility: hidden;
  }
</style>
