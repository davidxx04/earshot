<script lang="ts">
  import { diffText, FILLER } from '../../lib/textDiff';

  interface Props {
    active: boolean;
    ontext: (text: string) => void;
    onkey: (name: 'Enter' | 'Backspace' | 'Escape') => void;
  }

  let { active = $bindable(), ontext, onkey }: Props = $props();
  let input: HTMLInputElement;
  let before = FILLER;

  /** Shows or hides the keyboard of the phone. */
  export function toggle() {
    if (active) {
      input.blur();
    } else {
      reset();
      input.focus();
    }
  }

  function reset() {
    before = input.value = FILLER;
    input.setSelectionRange(FILLER.length, FILLER.length);
  }

  function oninput(event: Event) {
    const change = diffText(before, input.value);
    before = input.value;
    for (let i = 0; i < change.backspaces; i++) {
      onkey('Backspace');
    }
    if (change.text) {
      ontext(change.text);
    }
    // Starting over while the keyboard is still guessing a word would confuse it.
    if (!(event as InputEvent).isComposing && (input.value.length < FILLER.length || input.value.length > 200)) {
      reset();
    }
  }

  function onkeydown(event: KeyboardEvent) {
    if (event.key === 'Enter' || event.key === 'Escape') {
      event.preventDefault();
      onkey(event.key);
      reset();
    }
  }
</script>

<input
  bind:this={input}
  data-testid="remote-text"
  autocapitalize="off"
  autocomplete="off"
  autocorrect="off"
  spellcheck="false"
  enterkeyhint="go"
  aria-hidden="true"
  tabindex="-1"
  {oninput}
  {onkeydown}
  onfocus={() => (active = true)}
  onblur={() => (active = false)}
/>

<style>
  /* It only exists to bring up the keyboard. */
  input {
    position: absolute;
    bottom: 0;
    left: 0;
    width: 1px;
    height: 1px;
    padding: 0;
    border: 0;
    opacity: 0;
    /* Smaller sizes make some browsers zoom in. */
    font-size: 16px;
  }
</style>
