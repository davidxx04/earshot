<script lang="ts">
  import { onMount } from 'svelte';
  import { listWindows } from '../../lib/api';
  import { GestureRecognizer, type GestureEvent, type Point } from '../../lib/gestures';
  import Icon from '../../lib/Icon.svelte';
  import { t, type TextKey } from '../../lib/i18n';
  import { QUALITY_SETTINGS, type QualitySetting } from '../../lib/quality';
  import { qualityNames } from '../../lib/qualityNames';
  import type { WindowInfo } from '../../lib/types';
  import { Viewport } from '../../lib/viewport';
  import { app } from '../store.svelte';
  import { RemoteSocket, type CloseReason } from './remoteSocket';
  import { Screen, supportsVideo } from './screen';
  import TextInput from './TextInput.svelte';

  type Phase = 'choosing' | 'connecting' | 'live' | 'lost' | 'ended' | 'offline';

  let stage: HTMLDivElement;
  let canvas: HTMLCanvasElement;
  let textInput: TextInput;

  let phase = $state<Phase>('connecting');
  let windows = $state<WindowInfo[]>([]);
  let endReason = $state<CloseReason>('closed');
  let zoomed = $state(false);
  let locked = $state(false);
  let choosingQuality = $state(false);
  let ripples = $state<{ id: number; at: Point; kind: string }[]>([]);

  const viewport = new Viewport();
  const gestures = new GestureRecognizer();
  let socket: RemoteSocket | null = null;
  let screen: Screen;
  let ticking = false;
  let nextRipple = 0;
  /** Changes with every attempt and when the view is closed, so what arrives late from a previous one is ignored. */
  let attempt = 0;

  const pictureHints: Record<QualitySetting, TextKey> = {
    auto: 'pictureAutoHint',
    max: 'pictureMaxHint',
    high: 'pictureHighHint',
    saver: 'pictureSaverHint',
  };

  const reasons: Record<CloseReason, TextKey> = {
    windowClosed: 'remoteClosed',
    noWindow: 'remoteClosed',
    noCapture: 'remoteNoEncoder',
    noEncoder: 'remoteNoEncoder',
    taken: 'remoteTaken',
    closed: 'remoteClosed',
  };

  async function open(window: string | null) {
    const mine = ++attempt;
    socket?.close();
    socket = null;
    phase = 'connecting';
    locked = false;
    viewport.reset();
    place();
    const jpeg = !(await supportsVideo());
    if (mine !== attempt) {
      return;
    }
    socket = new RemoteSocket(
      { window, quality: app.pictureQuality, jpeg },
      {
        // Every connection starts without knowing it. The PC says it at once if it is locked.
        onStarted: () => (locked = false),
        onLocked: (value) => (locked = value),
        onTyping: (value) => textInput.show(value),
        onConfig: (codec, width, height) => {
          screen.configure(codec, width, height);
          viewport.setPicture({ width, height });
          phase = 'live';
          place();
        },
        onPicture: (packet) => screen.show(packet),
        onLost: () => (phase = 'lost'),
        onEnded: (reason) => {
          if (mine !== attempt) {
            return;
          }
          if (reason === 'noWindow') {
            void choose();
          } else {
            endReason = reason;
            phase = 'ended';
          }
        },
      },
    );
  }

  async function choose() {
    const mine = ++attempt;
    socket?.close();
    socket = null;
    phase = 'choosing';
    const list = await readWindows();
    if (mine === attempt) {
      windows = list ?? [];
      if (!list) {
        phase = 'offline';
      }
    }
  }

  /** Null if the PC cannot be reached. */
  async function readWindows(): Promise<WindowInfo[] | null> {
    try {
      return await listWindows();
    } catch {
      return null;
    }
  }

  /** Goes straight to the remembered program, or else asks. */
  async function begin() {
    const mine = ++attempt;
    phase = 'connecting';
    const list = await readWindows();
    if (mine !== attempt) {
      return;
    }
    windows = list ?? [];
    if (!list) {
      phase = 'offline';
    } else if (list.some((w) => w.selected)) {
      await open(null);
    } else {
      phase = 'choosing';
    }
  }

  /** Puts the canvas where the viewport says. */
  function place() {
    const { x, y, width } = viewport.rect;
    const scale = canvas.width > 0 ? width / canvas.width : 1;
    canvas.style.transform = `translate(${x}px, ${y}px) scale(${scale})`;
    zoomed = viewport.zoom > 1.01;
  }

  function resetZoom() {
    viewport.reset();
    place();
  }

  function point(event: PointerEvent): Point {
    const rect = stage.getBoundingClientRect();
    return { x: event.clientX - rect.left, y: event.clientY - rect.top };
  }

  function handle(events: GestureEvent[]) {
    for (const event of events) {
      if (event.type === 'pinch') {
        viewport.pinch(event.center, event.scale, event.dx, event.dy);
        place();
        continue;
      }
      const at = viewport.toNormalized(event.at);
      if (!at || phase !== 'live' || locked) {
        continue;
      }
      if (event.type === 'scroll') {
        const rect = viewport.rect;
        socket?.send({ type: 'scroll', ...at, dx: event.dx / rect.width, dy: event.dy / rect.height });
      } else {
        socket?.send({ type: event.type, ...at });
        showRipple(event.at, event.type);
        app.catchUp();
      }
    }
    keepTicking();
  }

  /** Some gestures depend on the time passing: a tap waits for a second one, and a press for being long. */
  function keepTicking() {
    if (!ticking && gestures.isWaiting) {
      ticking = true;
      requestAnimationFrame(() => {
        ticking = false;
        handle(gestures.tick(performance.now()));
      });
    }
  }

  function showRipple(at: Point, kind: string) {
    const id = nextRipple++;
    ripples.push({ id, at, kind });
    setTimeout(() => (ripples = ripples.filter((r) => r.id !== id)), 450);
  }

  function onpointerdown(event: PointerEvent) {
    // Touching the picture must not take the focus from the text box, or the keyboard would go down with every tap.
    event.preventDefault();
    stage.setPointerCapture(event.pointerId);
    const { x, y } = point(event);
    handle(gestures.down(event.pointerId, x, y, performance.now()));
  }

  function onpointermove(event: PointerEvent) {
    const { x, y } = point(event);
    handle(gestures.move(event.pointerId, x, y, performance.now()));
  }

  function onpointerup(event: PointerEvent) {
    handle(gestures.up(event.pointerId, performance.now()));
  }

  function key(name: string) {
    socket?.send({ type: 'key', key: name });
  }

  $effect(() => {
    const quality = app.pictureQuality;
    socket?.setQuality(quality);
  });

  onMount(() => {
    screen = new Screen(
      canvas,
      () => socket?.send({ type: 'keyframe' }),
      (seq) => socket?.ack(seq),
    );

    const resize = new ResizeObserver(() => {
      viewport.setScreen({ width: stage.clientWidth, height: stage.clientHeight });
      place();
    });
    resize.observe(stage);

    const onVisibility = () => socket?.setHidden(document.visibilityState === 'hidden');
    document.addEventListener('visibilitychange', onVisibility);

    // The phone does not turn its screen off while looking at the PC.
    let wakeLock: WakeLockSentinel | null = null;
    navigator.wakeLock?.request('screen').then(
      (lock) => (wakeLock = lock),
      () => undefined,
    );

    void begin();

    return () => {
      attempt++;
      resize.disconnect();
      document.removeEventListener('visibilitychange', onVisibility);
      void wakeLock?.release();
      socket?.close();
      screen.close();
    };
  });
</script>

<div class="remote" data-testid="remote-view" data-phase={phase}>
  <!-- svelte-ignore a11y_no_static_element_interactions -->
  <div bind:this={stage} class="stage" data-testid="stage" {onpointerdown} {onpointermove} {onpointerup} onpointercancel={() => gestures.cancel()}>
    <canvas bind:this={canvas} class:hidden={phase !== 'live' && phase !== 'lost'} data-testid="screen"></canvas>
    {#each ripples as ripple (ripple.id)}
      <span class="ripple {ripple.kind}" style:left="{ripple.at.x}px" style:top="{ripple.at.y}px"></span>
    {/each}
  </div>

  {#if locked && (phase === 'connecting' || phase === 'live')}
    <div class="panel" data-testid="remote-locked" role="status">
      <p>{t('remoteLocked')}</p>
    </div>
  {:else if phase === 'choosing'}
    <div class="panel" data-testid="window-picker">
      <h2>{t('chooseWindow')}</h2>
      {#each windows as window (window.id)}
        <button class="window" onclick={() => open(window.id)}>
          <img src="/api/remote/icon/{window.id}" alt="" onerror={(event) => ((event.currentTarget as HTMLElement).style.visibility = 'hidden')} />
          <span><strong>{window.processName}</strong><small>{window.title}</small></span>
        </button>
      {:else}
        <p>{t('noWindows')}</p>
      {/each}
    </div>
  {:else if phase === 'offline'}
    <div class="panel">
      <p>{t('unreachable')}</p>
      <button class="window" onclick={() => app.openHelp()}>{t('howToFix')}</button>
      <button class="window" onclick={begin}>{t('retry')}</button>
    </div>
  {:else if phase === 'ended'}
    <div class="panel">
      <p data-testid="remote-ended">{t(reasons[endReason])}</p>
      <button class="window" onclick={choose}>{t('chooseWindow')}</button>
    </div>
  {:else if phase === 'connecting' || phase === 'lost'}
    <p class="notice" role="status">{phase === 'lost' ? t('remoteLost') : t('remoteConnecting')}</p>
  {/if}

  <!-- Its keys must not take the focus from the text box either. -->
  <!-- svelte-ignore a11y_no_static_element_interactions -->
  <div class="bar" onpointerdown={(event) => event.preventDefault()}>
    <button aria-label={t('enter')} data-testid="key-enter" onclick={() => key('Enter')}><Icon name="enter" /></button>
    <button aria-label={t('backspace')} data-testid="key-backspace" onclick={() => key('Backspace')}><Icon name="backspace" /></button>
    <button class="text" aria-label={t('escape')} data-testid="key-escape" onclick={() => key('Escape')}>{t('escape')}</button>
    <span></span>
    <button
      class:on={choosingQuality}
      aria-label={t('pictureQuality')}
      aria-expanded={choosingQuality}
      data-testid="picture-quality"
      onclick={() => (choosingQuality = !choosingQuality)}><Icon name="tune" /></button
    >
    <button aria-label={t('resetZoom')} data-testid="reset-zoom" disabled={!zoomed} onclick={resetZoom}><Icon name="fit" /></button>
    <button aria-label={t('changeWindow')} data-testid="change-window" onclick={choose}><Icon name="windows" /></button>
    <button aria-label={t('close')} data-testid="close-remote" onclick={() => app.closeRemote()}><Icon name="close" /></button>
  </div>

  {#if choosingQuality}
    <div class="qualities" role="radiogroup" aria-label={t('pictureQuality')} data-testid="picture-qualities">
      {#each QUALITY_SETTINGS as setting (setting)}
        <button
          role="radio"
          aria-checked={app.pictureSetting === setting}
          class:on={app.pictureSetting === setting}
          data-testid="picture-{setting}"
          onclick={() => {
            app.setPictureSetting(setting);
            choosingQuality = false;
          }}
        >
          <strong>{t(qualityNames[setting])}</strong>
          <small>{t(pictureHints[setting])}</small>
        </button>
      {/each}
    </div>
  {/if}

  <TextInput
    bind:this={textInput}
    ontext={(text) => socket?.send({ type: 'text', text })}
    onkey={(name) => key(name)}
  />
</div>

<style>
  .remote {
    position: fixed;
    inset: 0;
    z-index: 10;
    display: flex;
    flex-direction: column;
    background: #000;
  }

  .stage {
    position: relative;
    flex: 1;
    min-height: 0;
    overflow: hidden;
    touch-action: none;
    user-select: none;
  }

  canvas {
    position: absolute;
    inset: 0 auto auto 0;
    transform-origin: 0 0;
  }

  canvas.hidden {
    visibility: hidden;
  }

  .ripple {
    position: absolute;
    width: 2.6rem;
    height: 2.6rem;
    margin: -1.3rem;
    border-radius: 50%;
    border: 3px solid var(--accent);
    pointer-events: none;
    animation: ripple 0.45s ease-out both;
  }

  .ripple.longPress {
    border-style: dashed;
  }

  @keyframes ripple {
    from {
      transform: scale(0.3);
      opacity: 1;
    }
    to {
      transform: scale(1);
      opacity: 0;
    }
  }

  .notice,
  .panel {
    position: absolute;
    inset: 0 0 3.4rem;
    margin: 0;
  }

  .notice {
    display: grid;
    place-items: center;
    pointer-events: none;
    text-shadow: 0 0 12px #000;
  }

  .panel {
    padding: max(env(safe-area-inset-top), 1.5rem) 1.25rem 1.5rem;
    overflow: auto;
    background: var(--background);
  }

  .panel h2 {
    margin-bottom: 1rem;
    font: 800 2.4rem/1 var(--title);
  }

  .window {
    width: 100%;
    min-height: 4rem;
    display: flex;
    align-items: center;
    gap: 1rem;
    padding: 0.6rem 0.9rem;
    margin-bottom: 0.4rem;
    border-radius: 1rem;
    background: var(--surface);
    text-align: left;
  }

  .window img {
    width: 2rem;
    height: 2rem;
  }

  .window span {
    min-width: 0;
  }

  .window strong,
  .window small {
    display: block;
    overflow: hidden;
    text-overflow: ellipsis;
    white-space: nowrap;
  }

  .window small {
    color: var(--muted);
  }

  .bar {
    display: flex;
    align-items: center;
    padding: 0 max(env(safe-area-inset-right), 0.4rem) env(safe-area-inset-bottom) max(env(safe-area-inset-left), 0.4rem);
    background: #0c0b0a;
  }

  .bar span {
    flex: 1;
  }

  .bar button {
    width: 2.95rem;
    height: 3.4rem;
    display: grid;
    place-items: center;
  }

  .bar button.on {
    color: var(--accent);
  }

  .bar .text {
    font-weight: 400;
    font-size: 0.95rem;
  }

  .qualities {
    position: absolute;
    right: max(env(safe-area-inset-right), 0.4rem);
    bottom: calc(3.4rem + env(safe-area-inset-bottom) + 0.4rem);
    width: min(20rem, calc(100% - 0.8rem));
    display: grid;
    gap: 0.3rem;
    padding: 0.4rem;
    border-radius: 1.1rem;
    background: var(--background);
    box-shadow: 0 8px 30px rgb(0 0 0 / 0.5);
  }

  .qualities button {
    display: grid;
    gap: 0.1rem;
    padding: 0.6rem 0.85rem;
    border-radius: 0.8rem;
    background: var(--surface);
    text-align: left;
  }

  .qualities button.on {
    background: var(--accent);
    color: var(--on-accent);
  }

  .qualities small {
    font-size: 0.8rem;
    opacity: 0.75;
  }
</style>
