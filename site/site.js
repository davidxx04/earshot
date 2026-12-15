// The opening of the landing page, what comes into view while scrolling, and the first screen that drifts behind the page.
// Nothing here runs for those who asked their system for less motion: the page is then shown as it ends.
(() => {
  const root = document.documentElement;
  const motion = root.classList.contains('motion');
  const wait = (ms) => new Promise((resolve) => setTimeout(resolve, ms));

  // Where each word of the opening stands in each of its four moments, as [left, top] in % of the screen. The card opens in
  // the middle third, so from the second moment on the big words keep to the sides.
  const PLACES = [
    [[40, 16], [6, 16], [70, 16], [4, 38]], // Hear
    [[47, 38], [68, 38], [4, 38], [68, 60]], // your PC
    [[36, 60], [16, 60], [74, 60], [8, 16]], // from
    [[42, 80], [66, 80], [2, 80], [62, 82]], // your phone
    [[47, 29], [16, 29], [82, 71], [30, 92]], // PC → phone
    [[34, 91], [78, 23], [12, 51], [72, 27]], // Windows 10 and 11
    [[48, 96], [6, 94], [70, 92], [14, 66]], // Free and open source
    [[60, 96], [58, 96], [36, 96], [82, 94]], // local time
  ];

  function localTime() {
    const now = new Date();
    const offset = -now.getTimezoneOffset() / 60;
    const time = now.toLocaleTimeString('en-GB', { hour: '2-digit', minute: '2-digit' });
    return `${time} GMT${offset >= 0 ? '+' : '-'}${Math.abs(offset)}`;
  }

  /** The card of the opening, as a clip of the dark first screen: a line, a tall card, a square, and the whole screen. */
  function clip(stage, kind) {
    const width = stage.clientWidth;
    const height = stage.clientHeight;
    const narrow = innerWidth < 700;
    const tall = narrow ? innerWidth * 0.56 : Math.min(innerWidth * 0.3, innerHeight * 0.5);
    const sizes = {
      line: [tall, 0],
      card: [tall, Math.min(innerHeight * 0.78, tall * 1.62)],
      square: narrow ? [innerWidth * 0.84, innerHeight * 0.62] : [innerWidth * 0.5, innerHeight * 0.84],
    };
    if (kind === 'full') {
      return 'inset(0px 0px 0px 0px round 0px)';
    }
    const [w, h] = sizes[kind];
    const top = (innerHeight - h) / 2;
    const side = (width - w) / 2;
    return `inset(${top}px ${side}px ${height - top - h}px ${side}px round 16px)`;
  }

  async function opening() {
    const hero = document.querySelector('.hero');
    const stage = hero.querySelector('.stage');
    const swoosh = hero.querySelector('.swoosh');
    const words = [...hero.querySelectorAll('.word')];
    hero.querySelector('.clock').textContent = localTime();

    const timers = [];
    const animations = [];
    let over = false;
    const at = (ms, step) => timers.push(setTimeout(step, ms));
    const place = (moment) =>
      words.forEach((word, i) => {
        const [left, top] = PLACES[i][moment];
        word.style.left = `${left}%`;
        word.style.top = `${top}%`;
      });
    const open = (from, to, duration, easing) =>
      animations.push(stage.animate([{ clipPath: clip(stage, from) }, { clipPath: clip(stage, to) }], { duration, easing, fill: 'forwards' }));

    function end(skipped = true) {
      if (over) {
        return;
      }
      over = true;
      timers.forEach(clearTimeout);
      if (skipped) {
        // From wherever the card and the metal are, quickly to where the opening ends.
        const quick = { duration: 650, easing: 'cubic-bezier(0.16, 1, 0.3, 1)', fill: 'forwards' };
        animations.push(stage.animate({ clipPath: clip(stage, 'full') }, quick), swoosh.animate({ transform: 'scale(1.75)' }, quick));
      }
      hero.querySelector('.words').classList.add('gone');
      root.classList.add('shown');
      setTimeout(() => {
        animations.forEach((animation) => animation.cancel());
        root.classList.remove('intro');
      }, 1600);
    }

    // Any wish to move on ends it at once.
    for (const event of ['wheel', 'touchstart', 'keydown', 'pointerdown']) {
      addEventListener(event, () => end(), { once: true, passive: true });
    }

    words.forEach((word) => (word.style.transition = 'none'));
    place(0);
    void hero.offsetWidth;
    words.forEach((word) => (word.style.transition = ''));
    await Promise.race([document.fonts.ready, wait(1500)]);
    if (over) {
      return;
    }

    const travel = 'cubic-bezier(0.76, 0, 0.24, 1)';
    words.forEach((word, i) => at(i * 55, () => word.classList.add('on')));
    animations.push(
      swoosh.animate(
        [
          { transform: 'scale(1.25) rotate(-16deg)', easing: 'cubic-bezier(0.16, 1, 0.3, 1)' },
          { transform: 'scale(1) rotate(0deg)', offset: 0.67, easing: travel },
          { transform: 'scale(1.75) rotate(0deg)' },
        ],
        { duration: 5600, fill: 'forwards' },
      ),
    );
    at(250, () => open('line', 'card', 1100, 'cubic-bezier(0.16, 1, 0.3, 1)'));
    at(950, () => place(1));
    at(1750, () => place(2));
    at(2550, () => place(3));
    at(3000, () => open('card', 'square', 800, travel));
    at(3750, () => open('square', 'full', 1050, travel));
    at(4500, () => end(false));
  }

  function watchWhatComesIntoView() {
    const items = document.querySelectorAll('[data-reveal]');
    if (!motion || !('IntersectionObserver' in window)) {
      items.forEach((item) => item.classList.add('in'));
      return;
    }
    const seen = new IntersectionObserver(
      (entries) => {
        for (const entry of entries) {
          if (entry.isIntersecting) {
            entry.target.classList.add('in');
            seen.unobserve(entry.target);
          }
        }
      },
      { rootMargin: '0px 0px -12% 0px', threshold: 0.15 },
    );
    items.forEach((item) => seen.observe(item));
  }

  /** The metal of the first screen sinks and grows while the page goes up over it. */
  function drift() {
    const layer = document.querySelector('.parallax');
    let queued = false;
    addEventListener(
      'scroll',
      () => {
        if (queued) {
          return;
        }
        queued = true;
        requestAnimationFrame(() => {
          queued = false;
          const y = Math.min(scrollY, innerHeight * 1.5);
          layer.style.transform = `translateY(${y * 0.4}px) scale(${1 + (y / innerHeight) * 0.15})`;
        });
      },
      { passive: true },
    );
  }

  if (!motion) {
    return;
  }
  watchWhatComesIntoView();
  drift();
  if (scrollY > 10) {
    // Back on a page already scrolled: no opening.
    root.classList.remove('intro');
    root.classList.add('shown');
  } else {
    void opening();
  }
})();
