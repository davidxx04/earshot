import { clientId, socketUrl } from '../../lib/api';
import { Backoff } from '../../lib/backoff';
import type { QualityName } from '../../lib/quality';
import { SilenceWatch } from '../../lib/silence';
import { readPacket, type Packet } from './screen';

/** The PC sends at least a ping every 4 seconds. */
const SILENCE_MS = 10_000;

/** Why the PC ended the view. */
export type CloseReason = 'windowClosed' | 'noWindow' | 'noCapture' | 'noEncoder' | 'taken' | 'closed';

export type HostMessage =
  | { type: 'started'; title: string; process: string }
  | { type: 'config'; codec: string; width: number; height: number }
  | { type: 'locked'; value: boolean }
  | { type: 'typing'; value: boolean }
  | { type: 'closed'; reason: CloseReason }
  | { type: 'ping' };

export interface RemoteEvents {
  onStarted(title: string): void;
  onConfig(codec: string, width: number, height: number): void;
  onPicture(packet: Packet): void;
  /** Windows was locked or unlocked. */
  onLocked(locked: boolean): void;
  /** After a tap: whether it landed where text goes. */
  onTyping(typing: boolean): void;
  /** The connection was lost. It is already trying again. */
  onLost(): void;
  /** The PC closed the view for good. */
  onEnded(reason: CloseReason): void;
}

export interface StartOptions {
  /** Id of the window, or null for the remembered program. */
  window: string | null;
  quality: QualityName;
  jpeg: boolean;
}

/** The WebSocket of the remote view: pictures in, gestures out. */
export class RemoteSocket {
  private socket: WebSocket | null = null;
  private readonly backoff = new Backoff();
  private retry: ReturnType<typeof setTimeout> | undefined;
  private finished = false;
  private hidden = document.visibilityState === 'hidden';
  private readonly silence = new SilenceWatch(SILENCE_MS);
  private readonly watch: ReturnType<typeof setInterval>;

  constructor(
    private readonly options: StartOptions,
    private readonly events: RemoteEvents,
  ) {
    this.watch = setInterval(() => this.checkSilence(), 2000);
    this.connect();
  }

  /** Sends a message if the connection is open. Gestures made without connection are lost on purpose. */
  send(message: object): void {
    if (this.socket?.readyState === WebSocket.OPEN) {
      this.socket.send(JSON.stringify(message));
    }
  }

  setQuality(quality: QualityName): void {
    if (quality !== this.options.quality) {
      this.options.quality = quality;
      this.send({ type: 'quality', quality });
    }
  }

  /** The PC sends a few pictures ahead, and waits for this before sending more. */
  ack(seq: number): void {
    this.send({ type: 'ack', seq });
  }

  /** In the background no pictures are sent, but the session stays open. */
  setHidden(hidden: boolean): void {
    this.hidden = hidden;
    this.send({ type: hidden ? 'pause' : 'resume' });
    if (!hidden && !this.finished && !this.socket) {
      this.connect();
    }
  }

  close(): void {
    this.finished = true;
    clearInterval(this.watch);
    clearTimeout(this.retry);
    this.send({ type: 'stop' });
    this.socket?.close();
    this.socket = null;
  }

  private connect(): void {
    clearTimeout(this.retry);
    const socket = new WebSocket(socketUrl(`/api/remote/ws?client=${clientId}`));
    socket.binaryType = 'arraybuffer';
    this.socket = socket;
    this.silence.heard(performance.now());
    socket.onopen = () => {
      this.send({ type: 'start', ...this.options });
      if (this.hidden) {
        this.send({ type: 'pause' });
      }
    };
    socket.onmessage = (event: MessageEvent<string | ArrayBuffer>) => {
      this.silence.heard(performance.now());
      if (typeof event.data === 'string') {
        this.onMessage(JSON.parse(event.data) as HostMessage);
      } else {
        this.events.onPicture(readPacket(event.data));
      }
    };
    socket.onclose = () => {
      if (this.socket === socket) {
        this.lost();
      }
    };
  }

  private checkSilence(): void {
    if (this.socket && this.silence.isDead(performance.now())) {
      const socket = this.socket;
      this.lost();
      socket.close();
    }
  }

  private lost(): void {
    this.socket = null;
    this.silence.stop();
    if (!this.finished) {
      this.events.onLost();
      this.retry = setTimeout(() => this.connect(), this.backoff.next());
    }
  }

  private onMessage(message: HostMessage): void {
    switch (message.type) {
      case 'started':
        this.backoff.reset();
        this.events.onStarted(message.title);
        break;
      case 'config':
        this.events.onConfig(message.codec, message.width, message.height);
        break;
      case 'typing':
        this.events.onTyping(message.value);
        break;
      case 'locked':
        this.events.onLocked(message.value);
        break;
      case 'closed':
        this.finished = true;
        clearInterval(this.watch);
        this.events.onEnded(message.reason);
        break;
    }
  }
}
