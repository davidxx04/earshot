import { clientId } from '../lib/api';
import { link } from '../lib/tunnel/link';
import { Backoff } from '../lib/backoff';
import { DelayTarget, jumpToLive, StallDetector, towardsLive } from '../lib/liveBuffer';
import { QUALITIES, type QualityName } from '../lib/quality';
import { SilenceWatch } from '../lib/silence';
import { Throughput } from '../lib/throughput';

export type EngineStatus = 'idle' | 'connecting' | 'playing' | 'reconnecting';

export interface EngineEvents {
  onChange(): void;
  /** The system paused the audio: a phone call, the headphones were unplugged... */
  onInterrupted(): void;
  /** The PC no longer knows this phone. */
  onUnauthorized(): void;
}

const TICK_MS = 1000;

/** The PC sends audio all the time, also in silence, so this long without any means that the connection is dead. */
const SILENCE_MS = 6000;

/** Seconds of already played audio to keep. */
const KEEP_BEHIND = 10;

/** Seconds of the buffer that are not touched when a new connection replaces the rest. */
const SPLICE_MARGIN = 0.1;

/** After a pause this quiet, the connection may have died without anybody noticing, so playing again also connects again. */
const RESUME_QUIET_MS = 1500;

const delayFor = (quality: QualityName) => new DelayTarget(QUALITIES[quality].fastTarget, QUALITIES[quality].target);

/**
 * Plays the live stream: reads it with fetch and feeds it to Media Source Extensions, reconnecting by itself.
 * The same <audio> element is used all the time, which is what keeps the lock screen controls alive.
 */
export class AudioEngine {
  status: EngineStatus = 'idle';
  quality: QualityName = 'high';

  private generation = 0;
  private source: MediaSource | null = null;
  private buffer: SourceBuffer | null = null;
  private mime = '';
  private request: AbortController | null = null;
  private wake: (() => void) | null = null;
  private timer: ReturnType<typeof setInterval> | undefined;
  private selfPaused = false;
  private connected = false;
  private readonly silence = new SilenceWatch(SILENCE_MS);
  private readonly stall = new StallDetector();
  private readonly throughput = new Throughput();
  private delay = delayFor(this.quality);

  constructor(
    private readonly audio: HTMLAudioElement,
    private readonly events: EngineEvents,
  ) {
    audio.addEventListener('playing', () => this.setStatus('playing'));
    // The buffer ran out while playing: the network needs more margin.
    audio.addEventListener('waiting', () => {
      if (this.status === 'playing' && !audio.paused) {
        this.delay.onStall();
      }
    });
    audio.addEventListener('pause', () => {
      if (!this.selfPaused && this.status !== 'idle' && !audio.ended) {
        this.events.onInterrupted();
      }
    });
    audio.addEventListener('error', () => {
      if (this.status !== 'idle') {
        this.closeSource();
        this.reconnect();
      }
    });
  }

  /** Real kbps of the last seconds. */
  get kbps(): number | null {
    return this.throughput.kbps(performance.now());
  }

  /** Seconds of audio waiting to be played. */
  get bufferSeconds(): number {
    return Math.max(0, this.bufferedEnd - this.audio.currentTime);
  }

  get isPaused(): boolean {
    return this.audio.paused;
  }

  /** Must be called from a tap the first time, because browsers do not let pages play sound by themselves. */
  start(quality: QualityName): void {
    if (this.status !== 'idle') {
      this.setQuality(quality);
      this.resume();
      return;
    }
    this.quality = quality;
    this.delay = delayFor(quality);
    this.generation++;
    this.setStatus('connecting');
    this.openSource();
    this.timer = setInterval(() => this.tick(), TICK_MS);
    void this.run(this.generation);
  }

  stop(): void {
    this.generation++;
    clearInterval(this.timer);
    this.request?.abort();
    this.wake?.();
    this.selfPaused = true;
    this.audio.pause();
    this.closeSource();
    this.audio.removeAttribute('src');
    this.audio.load();
    this.throughput.reset();
    this.setStatus('idle');
  }

  /**
   * Silences it at once, while the stream goes on. The user paused, and what is still in the buffer was played on the PC before
   * the pause, so there is nothing to wait for. Pausing the element also keeps the lock screen in step with it.
   */
  hold(): void {
    if (this.status !== 'idle' && !this.audio.paused) {
      this.selfPaused = true;
      this.audio.pause();
    }
  }

  /**
   * Skips what is buffered beyond the target. After a command (next, seek, a tap in the remote view...) what is buffered is from
   * before it, so this makes its effect heard sooner.
   */
  catchUp(): void {
    if (this.status !== 'idle' && !this.audio.paused) {
      this.keepAtLive();
    }
  }

  /** Plays again from live, after a pause here or of the system. */
  resume(): void {
    if (!this.audio.paused) {
      return;
    }
    this.keepAtLive();
    this.play();
    if (this.silence.quietFor(performance.now()) > RESUME_QUIET_MS) {
      this.reconnect();
    }
  }

  setQuality(quality: QualityName): void {
    if (quality !== this.quality) {
      this.quality = quality;
      this.delay = delayFor(quality);
      this.throughput.reset();
      this.reconnect();
    }
  }

  /** Connects again right now, without waiting for the backoff. */
  reconnect(): void {
    if (this.status !== 'idle') {
      this.request?.abort();
      this.wake?.();
    }
  }

  private async run(generation: number): Promise<void> {
    const backoff = new Backoff();
    while (generation === this.generation) {
      try {
        await this.download(generation, backoff);
      } catch {
        // Any problem is treated the same way: connect again.
      }
      this.connected = false;
      this.silence.stop();
      if (generation !== this.generation) {
        return;
      }
      this.setStatus('reconnecting');
      await this.sleep(backoff.next());
    }
  }

  private async download(generation: number, backoff: Backoff): Promise<void> {
    const request = new AbortController();
    this.request = request;
    this.silence.heard(performance.now());
    const response = await link.stream(`/api/stream?quality=${this.quality}&client=${clientId}`, request.signal);
    if (response.status === 401) {
      this.events.onUnauthorized();
    }
    if (!response.ok || !response.body) {
      throw new Error(`stream: ${response.status}`);
    }
    // Only now, so what was buffered keeps playing while the connection is made.
    await this.prepareBuffer();
    this.connected = true;
    this.stall.reset(performance.now());
    const reader = response.body.getReader();
    for (;;) {
      const { value, done } = await reader.read();
      if (done || generation !== this.generation || request.signal.aborted) {
        return;
      }
      backoff.reset();
      this.silence.heard(performance.now());
      this.throughput.add(value.length, performance.now());
      await this.append(value);
      if (this.status === 'reconnecting' && !this.audio.paused && this.bufferSeconds > 0.2) {
        this.setStatus('playing');
      }
    }
  }

  /**
   * Leaves the buffer ready for a new connection. The stream starts with about two seconds that were already sent, so what had
   * not been played yet is thrown away: otherwise it would be heard twice, and the delay would grow.
   */
  private async prepareBuffer(): Promise<void> {
    if (!this.source || this.source.readyState !== 'open') {
      this.openSource();
    }
    const source = this.source!;
    if (source.readyState !== 'open') {
      await new Promise((resolve) => source.addEventListener('sourceopen', resolve, { once: true }));
    }
    const { mime } = QUALITIES[this.quality];
    if (!this.buffer) {
      this.buffer = source.addSourceBuffer(mime);
      this.buffer.mode = 'sequence';
      this.mime = mime;
      return;
    }
    const buffer = this.buffer;
    await this.idle(buffer);
    buffer.abort();
    const cut = this.audio.currentTime + SPLICE_MARGIN;
    if (this.bufferedEnd > cut) {
      buffer.remove(cut, Infinity);
      await this.idle(buffer);
    }
    if (mime !== this.mime) {
      buffer.changeType(mime);
      this.mime = mime;
    }
    buffer.mode = 'sequence';
    buffer.timestampOffset = Math.max(this.bufferedEnd, this.audio.currentTime);
  }

  private async append(data: Uint8Array<ArrayBuffer>): Promise<void> {
    const buffer = this.buffer;
    if (!buffer) {
      throw new Error('no buffer');
    }
    await this.idle(buffer);
    try {
      buffer.appendBuffer(data);
    } catch (error) {
      if (!(error instanceof DOMException) || error.name !== 'QuotaExceededError') {
        throw error;
      }
      if (this.audio.paused) {
        this.keepAtLive();
      }
      buffer.remove(0, Math.max(0.1, this.audio.currentTime - 1));
      await this.idle(buffer);
      buffer.appendBuffer(data);
    }
    await this.idle(buffer);
  }

  private tick(): void {
    const now = performance.now();
    if (this.silence.isDead(now)) {
      // It is waiting for something that is not coming. Let the retry with backoff do its work.
      this.silence.stop();
      this.request?.abort();
    }
    if (this.audio.paused) {
      this.keepAtLive();
    } else {
      if (this.connected && this.stall.check(this.audio.currentTime, now)) {
        this.stall.reset(now);
        this.reconnect();
      }
      const live = jumpToLive(this.audio.currentTime, this.bufferedEnd, this.delay.value);
      if (live !== null) {
        this.audio.currentTime = live;
      }
    }
    const buffer = this.buffer;
    if (buffer && !buffer.updating && this.audio.currentTime > KEEP_BEHIND * 3 && this.source?.readyState === 'open') {
      buffer.remove(0, this.audio.currentTime - KEEP_BEHIND);
    }
    this.events.onChange();
  }

  private keepAtLive(): void {
    const live = towardsLive(this.audio.currentTime, this.bufferedEnd, this.delay.value);
    if (live !== null) {
      this.audio.currentTime = live;
    }
  }

  private openSource(): void {
    this.closeSource();
    this.source = new MediaSource();
    this.audio.src = URL.createObjectURL(this.source);
    this.play();
  }

  private closeSource(): void {
    if (this.audio.src.startsWith('blob:')) {
      URL.revokeObjectURL(this.audio.src);
    }
    this.source = null;
    this.buffer = null;
  }

  private play(): void {
    this.selfPaused = false;
    // It stays pending until there is data, and fails if the source changes meanwhile. Neither matters here.
    this.audio.play().catch(() => undefined);
  }

  private get bufferedEnd(): number {
    const { buffered } = this.audio;
    return buffered.length > 0 ? buffered.end(buffered.length - 1) : 0;
  }

  private idle(buffer: SourceBuffer): Promise<void> {
    return buffer.updating
      ? new Promise((resolve) => buffer.addEventListener('updateend', () => resolve(), { once: true }))
      : Promise.resolve();
  }

  private sleep(ms: number): Promise<void> {
    return new Promise((resolve) => {
      const timer = setTimeout(done, ms);
      const self = this;
      function done() {
        clearTimeout(timer);
        self.wake = null;
        resolve();
      }
      this.wake = done;
    });
  }

  private setStatus(status: EngineStatus): void {
    if (status !== this.status) {
      this.status = status;
      this.events.onChange();
    }
  }
}
