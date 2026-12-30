// The video of Earshot at work. The phone of the first screen travels to its place in the video while the PC comes up beside
// it; then the video plays, and on a wide window it makes room for the three texts. A line over each text fills while the
// video shows it. Without motion the video is a box of the page, with its controls.
(() => {
  const root = document.documentElement;
  const film = document.querySelector('.film');
  const track = film.querySelector('.track');
  const pin = film.querySelector('.pin');
  const screen = film.querySelector('.screen');
  const video = film.querySelector('video');
  const features = film.querySelector('.features');
  const texts = [...features.children];
  const original = document.querySelector('.hero .phone img');

  // The two cuts of the video, with the place of the phone in each one.
  const WIDE = { name: 'earshot', poster: 'poster', w: 1920, h: 1080, phone: { x: 1408, y: 116, w: 436, r: 42 }, edge: 1340 };
  const TALL = { name: 'earshot-tall', poster: 'poster-tall', w: 1080, h: 1920, phone: { x: 541, y: 838, w: 507, r: 48 }, edge: 760 };
  // Where each text is in the video, in seconds.
  const PARTS = [
    [0, 2.45],
    [2.45, 17],
    [17, 30.85],
  ];
  // In windows of scroll: the video has the whole window, it makes room for the texts, and they stay a little.
  const HOLD = 0.6;
  const SETTLE = 0.6;
  const REST = 0.25;

  const clamp = (n) => Math.min(1, Math.max(0, n));
  const mix = (a, b, t) => a + (b - a) * t;
  const soft = (t) => (t < 0.5 ? 4 * t ** 3 : 1 - (-2 * t + 2) ** 3 / 2);

  let cut;
  let settles; // on a wide window; on a phone the texts come after the video
  let sharp = false; // the 4K file, for a big screen that can play it
  let loaded = false;
  let playing = false;

  function load() {
    loaded = true;
    const file = `video/${cut === WIDE && sharp ? 'earshot-4k' : cut.name}.mp4`;
    if (video.getAttribute('src') !== file) {
      const time = video.currentTime;
      video.src = file;
      video.currentTime = time;
    }
    video.preload = 'auto';
    if (playing) {
      start();
    }
  }

  function start() {
    // Some phones do not start a video by themselves to save battery: then it has its controls.
    video.play().catch((error) => {
      if (error.name === 'NotAllowedError') {
        video.controls = true;
      }
    });
  }

  function play(on) {
    if (on === playing) {
      return;
    }
    playing = on;
    if (!on) {
      video.pause();
    } else if (loaded) {
      start();
    } else {
      load();
    }
  }

  async function canPlaySharp() {
    const type = 'video/mp4; codecs="av01.0.12M.08"';
    if (innerWidth * devicePixelRatio < 2000 || !video.canPlayType(type)) {
      return false;
    }
    const kind = { contentType: type, width: 3840, height: 2160, bitrate: 2_300_000, framerate: 30 };
    const info = await navigator.mediaCapabilities?.decodingInfo({ type: 'file', video: kind }).catch(() => null);
    return Boolean(info?.smooth);
  }

  /** The cut that suits the window, and its poster. */
  function choose() {
    const next = innerWidth < innerHeight * 0.8 ? TALL : WIDE;
    if (next === cut) {
      return;
    }
    cut = next;
    film.classList.toggle('tall', cut === TALL);
    video.width = cut.w;
    video.height = cut.h;
    video.poster = `video/${cut.poster}.webp`;
    if (loaded) {
      load();
    }
  }

  function arrange() {
    settles = cut === WIDE && innerHeight >= 560;
    film.classList.toggle('settles', settles);
    track.style.height = `${(1 + HOLD + (settles ? SETTLE + REST : 0)) * 100}svh`;
    const parent = settles ? pin : film;
    if (features.parentNode !== parent) {
      parent.append(features);
    }
  }

  if (!root.classList.contains('motion')) {
    choose();
    video.src = `video/${cut.name}.mp4`;
    return;
  }

  const traveller = original.cloneNode();
  traveller.className = 'traveller';
  traveller.alt = '';
  document.body.append(traveller);
  let from; // where the phone of the first screen is in the page, without the transforms of its entrance

  function measure() {
    let x = 0;
    let y = 0;
    for (let e = original; e; e = e.offsetParent) {
      x += e.offsetLeft;
      y += e.offsetTop;
    }
    from = { x, y, w: original.offsetWidth, h: original.offsetHeight };
    traveller.style.width = `${from.w}px`;
    traveller.style.height = `${from.h}px`;
  }

  function place() {
    const W = pin.clientWidth;
    const H = pin.clientHeight;
    const y = -film.getBoundingClientRect().top;
    const fit = Math.min(W / cut.w, H / cut.h); // from the pixels of the cut to the ones of the window

    // The video makes room for the texts.
    const s = settles ? soft(clamp((y - H * HOLD) / (H * SETTLE))) : 0;
    let now = { x: 0, y: 0, w: W, h: H, r: 0 };
    if (s > 0) {
      const room = H - features.offsetHeight - 85;
      const w = Math.min(W - (W > 900 ? 80 : 0), (room * cut.w) / cut.h);
      const h = (w * cut.h) / cut.w;
      now = { x: mix(0, (W - w) / 2, s), y: mix(0, 28 + (room - h) / 2, s), w: mix(W, w, s), h: mix(H, h, s), r: w < W ? 20 * clamp(s * 4) : 0 };
    }
    screen.style.clipPath = `inset(${now.y}px ${W - now.x - now.w}px ${H - now.y - now.h}px ${now.x}px round ${now.r}px)`;
    const size = Math.min(now.w / cut.w, now.h / cut.h) / fit;
    video.style.transform = `translate(${now.x + (now.w - W) / 2}px, ${now.y + (now.h - H) / 2}px) scale(${size})`;
    texts.forEach((text) => text.classList.toggle('ready', s > 0.55));

    // The phone leaves once the whole of it has been seen, and arrives as the video fills the window.
    const leaves = Math.max(0, from.y + from.h - H + 24);
    const t = clamp((scrollY - leaves) / (film.offsetTop - leaves));
    const g = soft(t);
    const k = (cut.phone.w * fit) / from.w;
    const left = (W - cut.w * fit) / 2 + cut.phone.x * fit;
    const top = (H - cut.h * fit) / 2 + cut.phone.y * fit;
    const scale = mix(1, k, g);
    const away = scrollY > leaves && root.classList.contains('shown');
    traveller.style.transform = `translate(${mix(from.x, left, g)}px, ${mix(from.y - leaves, top, g)}px) scale(${scale})`;
    traveller.style.borderRadius = `${mix(35, (cut.phone.r * fit) / scale, g)}px`;
    traveller.style.boxShadow = `0 0 0 ${mix(1, 12 * fit, g) / scale}px rgb(${mix(40, 32, g)} ${mix(41, 36, g)} ${mix(43, 44, g)})`;
    traveller.style.opacity = away && t < 1 ? 1 : 0;
    traveller.style.transitionDuration = t < 1 ? '0ms' : '';
    original.style.visibility = away ? 'hidden' : '';
    // The PC comes up with the page; the place of its phone waits for the one that travels.
    const hidden = cut === WIDE ? `inset(0 ${100 - (cut.edge / cut.w) * 100}% 0 0)` : `inset(0 0 ${100 - (cut.edge / cut.h) * 100}% 0)`;
    video.style.clipPath = t < 1 ? hidden : 'none';
    video.style.opacity = clamp((t - 0.35) / 0.5);

    play(y >= 0 && y < track.offsetHeight - H * 0.4);
  }

  function lines() {
    texts.forEach((text, i) => {
      const [start, end] = PARTS[i];
      text.style.setProperty('--p', clamp((video.currentTime - start) / (end - start)));
    });
    if (playing) {
      requestAnimationFrame(lines);
    }
  }

  let queued = false;
  function ask() {
    if (!queued) {
      queued = true;
      requestAnimationFrame(() => {
        queued = false;
        place();
      });
    }
  }

  function resized() {
    choose();
    arrange();
    measure();
    ask();
  }

  film.classList.add('pinned');
  video.controls = false;
  video.addEventListener('play', lines);
  texts.forEach((text, i) =>
    text.addEventListener('click', () => {
      if (settles) {
        video.currentTime = PARTS[i][0] + 0.01;
      }
    }),
  );
  choose();
  arrange();
  measure();
  place();
  addEventListener('scroll', ask, { passive: true });
  addEventListener('resize', resized);
  addEventListener('load', async () => {
    resized();
    sharp = await canPlaySharp();
    // The video is there before it is needed, but after the first screen.
    setTimeout(load, 1500);
  });
})();
