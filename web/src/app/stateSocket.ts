import { checkSession, clientId, openSocket } from '../lib/api';
import { TunnelSocket } from '../lib/tunnel/link';
import { Backoff } from '../lib/backoff';
import type { PhoneState } from '../lib/types';

/** The PC sends something at least every 5 seconds. Silence for longer than this means that the connection is dead. */
const SILENCE_MS = 12_000;

/** A connection that takes longer than this to open is not going to. */
const CONNECT_MS = 8000;

/** When there is news about the network, less patience is needed: a bit more than the PC takes to speak, or to accept a connection. */
const DOUBTFUL_OPEN_MS = 6500;
const DOUBTFUL_CONNECT_MS = 2500;

export interface SocketEvents {
  onState(state: PhoneState): void;
  onOnline(): void;
  onOffline(): void;
  onUnpaired(): void;
}

/** The WebSocket that brings the state of the PC. Reconnects by itself. */
export class StateSocket {
  private socket: TunnelSocket | null = null;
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
    const socket = openSocket(`/api/ws?client=${clientId}`);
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

  /** Something about the network has changed, or the phone is being looked at again. */
  private connectNow(): void {
    const silent = performance.now() - this.lastMessage;
    const limit = this.socket?.readyState === TunnelSocket.OPEN ? DOUBTFUL_OPEN_MS : DOUBTFUL_CONNECT_MS;
    if (!this.stopped && (!this.socket || silent > limit)) {
      this.connect();
    }
  }

  private sendListening(): void {
    if (this.socket?.readyState === TunnelSocket.OPEN) {
      this.socket.send(JSON.stringify({ type: 'listening', value: this.listening }));
    }
  }

  private checkSilence(): void {
    const limit = this.socket?.readyState === TunnelSocket.CONNECTING ? CONNECT_MS : SILENCE_MS;
    if (this.socket && performance.now() - this.lastMessage > limit) {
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
