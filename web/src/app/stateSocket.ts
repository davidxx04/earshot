import { checkSession, clientId, socketUrl } from '../lib/api';
import { Backoff } from '../lib/backoff';
import type { PhoneState } from '../lib/types';

/** The PC sends something at least every 5 seconds. Silence for longer than this means that the connection is dead. */
const SILENCE_MS = 12_000;

export interface SocketEvents {
  onState(state: PhoneState): void;
  onOnline(): void;
  onOffline(): void;
  onUnpaired(): void;
}

/** The WebSocket that brings the state of the PC. Reconnects by itself. */
export class StateSocket {
  private socket: WebSocket | null = null;
  private readonly backoff = new Backoff();
  private retry: ReturnType<typeof setTimeout> | undefined;
  private lastMessage = 0;
  private listening = false;
  private stopped = false;

  constructor(private readonly events: SocketEvents) {
    setInterval(() => this.checkSilence(), 3000);
    addEventListener('online', () => this.connectNow());
    document.addEventListener('visibilitychange', () => {
      if (document.visibilityState === 'visible') {
        this.connectNow();
      }
    });
  }

  connect(): void {
    this.stopped = false;
    clearTimeout(this.retry);
    this.drop();
    const socket = new WebSocket(socketUrl(`/api/ws?client=${clientId}`));
    this.socket = socket;
    this.lastMessage = performance.now();
    socket.onopen = () => {
      this.backoff.reset();
      this.events.onOnline();
      this.sendListening();
    };
    socket.onmessage = (event: MessageEvent<string>) => {
      this.lastMessage = performance.now();
      const message = JSON.parse(event.data) as PhoneState | { type: 'ping' };
      if (message.type === 'state') {
        this.events.onState(message);
      }
    };
    socket.onclose = () => void this.onClosed();
  }

  stop(): void {
    this.stopped = true;
    clearTimeout(this.retry);
    this.drop();
  }

  /** Tells the PC whether this phone wants audio, also while the stream is reconnecting. */
  setListening(listening: boolean): void {
    this.listening = listening;
    this.sendListening();
  }

  private connectNow(): void {
    if (!this.stopped && this.socket?.readyState !== WebSocket.OPEN && this.socket?.readyState !== WebSocket.CONNECTING) {
      this.connect();
    }
  }

  private sendListening(): void {
    if (this.socket?.readyState === WebSocket.OPEN) {
      this.socket.send(JSON.stringify({ type: 'listening', value: this.listening }));
    }
  }

  private checkSilence(): void {
    if (this.socket?.readyState === WebSocket.OPEN && performance.now() - this.lastMessage > SILENCE_MS) {
      this.drop();
      void this.onClosed();
    }
  }

  private async onClosed(): Promise<void> {
    this.socket = null;
    if (this.stopped) {
      return;
    }
    this.events.onOffline();
    this.retry = setTimeout(() => this.connect(), this.backoff.next());
    // A WebSocket does not say why it was rejected, so ask.
    if ((await checkSession()) === 'unpaired') {
      this.stop();
      this.events.onUnpaired();
    }
  }

  private drop(): void {
    if (this.socket) {
      this.socket.onopen = this.socket.onmessage = this.socket.onclose = null;
      this.socket.close();
      this.socket = null;
    }
  }
}
