/** Pixels per second. Slow enough to read while it moves. */
const SPEED = 32;
/** Rest at each end, in milliseconds. */
const REST = 1400;

export interface MarqueeOptions {
  /** The text shown. When it changes, the line is measured again. */
  text: string;
  /** Hidden under another screen: no need to move. */
  paused?: boolean;
}

/**
 * A line that does not fit slides to its end and back, resting at each end. Lines that fit stay still.
 *
 * It is cheap: the browser moves the text on the GPU, with no JavaScript and no layout while it moves, and it stops by itself
 * when the screen is off or the app is in the background. The line is only measured when its text or its width change. While it
 * moves the element has the class `moving`, for the styles that put it on one line; its first child is what moves.
 * Nothing moves for people who ask their phone for less motion.
 */
export function marquee(element: HTMLElement, options: MarqueeOptions) {
  const calm = matchMedia('(prefers-reduced-motion: reduce)');
  let current = options;
  let animation: Animation | undefined;
  let width = 0;

  function measure() {
    animation?.cancel();
    animation = undefined;
    element.classList.remove('moving');
    const line = element.firstElementChild as HTMLElement | null;
    const overflows = element.scrollHeight > element.clientHeight + 1 || element.scrollWidth > element.clientWidth + 1;
    if (!line || !overflows || calm.matches) {
      return;
    }
    element.classList.add('moving');
    const style = getComputedStyle(element);
    const room = element.clientWidth - parseFloat(style.paddingLeft) - parseFloat(style.paddingRight);
    const distance = line.getBoundingClientRect().width - room;
    if (distance <= 1) {
      element.classList.remove('moving');
      return;
    }
    const move = (distance / SPEED) * 1000;
    const rest = REST / (move + 2 * REST);
    animation = line.animate(
      [
        { transform: 'translateX(0)', offset: 0 },
        { transform: 'translateX(0)', offset: rest, easing: 'ease-in-out' },
        { transform: `translateX(${-distance}px)`, offset: 1 - rest },
        { transform: `translateX(${-distance}px)`, offset: 1 },
      ],
      { duration: move + 2 * REST, iterations: Infinity, direction: 'alternate' },
    );
    if (current.paused) {
      animation.pause();
    }
  }

  // Going from two lines to one changes the height, not the width: only a new width needs a new measure.
  const resized = new ResizeObserver(() => {
    if (element.clientWidth !== width) {
      width = element.clientWidth;
      measure();
    }
  });
  resized.observe(element);
  // The width of the text is only right once its font is there.
  void document.fonts.ready.then(measure);
  calm.addEventListener('change', measure);

  return {
    update(next: MarqueeOptions) {
      const changed = next.text !== current.text;
      current = next;
      if (changed) {
        // After the new text is laid out.
        requestAnimationFrame(measure);
      } else if (next.paused) {
        animation?.pause();
      } else {
        animation?.play();
      }
    },
    destroy() {
      animation?.cancel();
      resized.disconnect();
      calm.removeEventListener('change', measure);
    },
  };
}
