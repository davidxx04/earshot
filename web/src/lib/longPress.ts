import type { Action } from 'svelte/action';

export const LONG_PRESS_MS = 450;

/** Pixels a finger can move and still be pressing, not scrolling. */
const MOVE_TOLERANCE = 10;

/**
 * Calls the function when a finger stays on the element for a moment, or on a right click. The click that comes after a long
 * press is cancelled, so a long press on a song opens its menu without playing it.
 */
export const longPress: Action<HTMLElement, (() => void) | undefined> = (node, initial) => {
  let onpress = initial;
  let timer: ReturnType<typeof setTimeout> | undefined;
  let start: { x: number; y: number } | null = null;
  let fired = false;

  const cancel = () => {
    clearTimeout(timer);
    timer = undefined;
    start = null;
  };

  const fire = () => {
    cancel();
    if (onpress) {
      fired = true;
      navigator.vibrate?.(10);
      onpress();
    }
  };

  const down = (event: PointerEvent) => {
    fired = false;
    if (!onpress || (event.pointerType === 'mouse' && event.button !== 0)) {
      return;
    }
    start = { x: event.clientX, y: event.clientY };
    timer = setTimeout(fire, LONG_PRESS_MS);
  };

  const move = (event: PointerEvent) => {
    if (start && Math.hypot(event.clientX - start.x, event.clientY - start.y) > MOVE_TOLERANCE) {
      cancel();
    }
  };

  const click = (event: MouseEvent) => {
    if (fired) {
      fired = false;
      event.preventDefault();
      event.stopImmediatePropagation();
    }
  };

  // A right click, or the browser noticed the long press before the timer.
  const menu = (event: Event) => {
    event.preventDefault();
    if (onpress && !fired) {
      fire();
    }
  };

  node.addEventListener('pointerdown', down);
  node.addEventListener('pointermove', move);
  node.addEventListener('pointerup', cancel);
  node.addEventListener('pointercancel', cancel);
  node.addEventListener('pointerleave', cancel);
  node.addEventListener('click', click, true);
  node.addEventListener('contextmenu', menu);

  return {
    update(next) {
      onpress = next;
    },
    destroy() {
      cancel();
      node.removeEventListener('pointerdown', down);
      node.removeEventListener('pointermove', move);
      node.removeEventListener('pointerup', cancel);
      node.removeEventListener('pointercancel', cancel);
      node.removeEventListener('pointerleave', cancel);
      node.removeEventListener('click', click, true);
      node.removeEventListener('contextmenu', menu);
    },
  };
};
