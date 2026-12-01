import { decodeEnvelope, encodeEnvelope, Reassembler, split } from './frames';
import { loadHost, roomOf, saveHost, signedByHost } from './hostInfo';

/**
 * The connection to the PC: a direct WebRTC connection (through a relay only when the networks make a direct one impossible).
 * The PC is found through its room in the server that also serves this app: the phone sends an offer there, the PC answers with
 * its signature, and the server leaves once the connection is open. Then everything goes through data channels, which the PC
 * turns into the requests and WebSockets the app used before (see PeerTunnel.cs on the host):
 *
 * - `rpc`: requests and responses, and a ping every two seconds in both directions.
 * - `ws /path`: a WebSocket. `get /path`: a response that never ends (the audio).
 */
export type LinkProblem = 'unpaired' | 'offline' | 'unreachable' | 'identity';

export class LinkError extends Error {
  constructor(readonly problem: LinkProblem) {
    super(`Cannot reach the PC: ${problem}`);
  }
}

export type LinkKind = 'unknown' | 'direct' | 'relay';

interface Header {
  id?: number;
  method?: string;
  path?: string;
  type?: string;
  token?: string;
  status?: number;
  device?: string;
}

interface SignalMessage {
  type: string;
  online?: boolean;
  sdp?: string;
  signature?: string;
  candidate?: string;
  mid?: string;
  reason?: string;
}

/** A pipe that has to end when the connection does: data channels say nothing when their connection is closed. */
interface Pipe {
  abort(): void;
}

const CONNECT_MS = 15_000;
const REQUEST_MS = 30_000;
/** The PC pings every two seconds. */
const SILENCE_MS = 9_000;
const SILENCE_WHEN_BACK_MS = 6_000;
/** Before using it: two pings missed. */
const STALE_MS = 5_000;
const MAX_MESSAGE = 16 * 1024 * 1024;
const FALLBACK_ICE: RTCIceServer[] = [{ urls: ['stun:stun.cloudflare.com:3478', 'stun:stun.l.google.com:19302'] }];

export class HostLink {
  state: 'idle' | 'connecting' | 'connected' = 'idle';
  kind: LinkKind = 'unknown';

  private pc: RTCPeerConnection | null = null;
  private rpc: RTCDataChannel | null = null;
  private connecting: Promise<void> | null = null;
  private readonly pending = new Map<number, { resolve: (reply: { header: Header; body: Uint8Array<ArrayBuffer> }) => void; reject: (error: Error) => void }>();
  private readonly pipes = new Set<Pipe>();
  private readonly listeners = new Set<() => void>();
  private nextId = 1;
  private lastHeard = 0;
  private iceServers: RTCIceServer[] | null = null;
  private watching = false;

  /** Called when the state or the kind changes. Returns a function that stops it. */
  onChange(listener: () => void): () => void {
    this.listeners.add(listener);
    return () => this.listeners.delete(listener);
  }

  connect(): Promise<void> {
    // A page that was frozen in the background may still believe in a connection that the PC closed long ago.
    if (this.state === 'connected' && this.pc && performance.now() - this.lastHeard > STALE_MS) {
      this.drop(this.pc);
    }
    if (this.state === 'connected') {
      return Promise.resolve();
    }
    this.connecting ??= this.open().finally(() => (this.connecting = null));
    return this.connecting;
  }

  /** Forgets the connection, for example after pairing with another PC. */
  reset(): void {
    if (this.pc) {
      this.drop(this.pc);
    }
  }

  /** A request, as fetch would make it. */
  async fetch(path: string, init: { method?: string; body?: string; signal?: AbortSignal } = {}): Promise<Response> {
    await this.connect();
    const method = init.method ?? 'GET';
    const body = init.body === undefined ? new Uint8Array() : new TextEncoder().encode(init.body);
    const reply = await this.call({ method, path, type: init.body === undefined ? undefined : 'application/json' }, body, init.signal);
    const status = reply.header.status ?? 502;
    const host = loadHost();
    if (host && reply.header.device) {
      saveHost({ ...host, device: reply.header.device });
    } else if (host && path === '/api/unpair' && status < 300) {
      saveHost({ key: host.key });
    }
    const empty = status === 204 || status === 304 || reply.body.length === 0;
    return new Response(empty ? null : reply.body, {
      status: status >= 200 && status <= 599 ? status : 502,
      headers: reply.header.type ? { 'content-type': reply.header.type } : {},
    });
  }

  /** A response that never ends, read as a stream. */
  async stream(path: string, signal?: AbortSignal): Promise<Response> {
    const channel = await this.channel(`get ${path}`);
    return new Promise((resolve, reject) => {
      const reassembler = new Reassembler(MAX_MESSAGE);
      let controller!: ReadableStreamDefaultController<Uint8Array<ArrayBuffer>>;
      let started = false;
      let done = false;
      const body = new ReadableStream<Uint8Array<ArrayBuffer>>({
        start: (c) => (controller = c),
        cancel: () => end(),
      });
      const end = (error?: Error) => {
        if (done) {
          return;
        }
        done = true;
        this.pipes.delete(pipe);
        channel.close();
        if (!started) {
          reject(error ?? new LinkError('unreachable'));
        } else if (error) {
          controller.error(error);
        } else {
          controller.close();
        }
      };
      const pipe: Pipe = { abort: () => end(new LinkError('unreachable')) };
      this.pipes.add(pipe);
      signal?.addEventListener('abort', () => end(new DOMException('Aborted', 'AbortError')));
      channel.onclose = () => end();
      channel.onmessage = (event: MessageEvent<ArrayBuffer>) => {
        const message = reassembler.add(new Uint8Array(event.data));
        if (!message || done) {
          return;
        }
        if (started) {
          controller.enqueue(message.data);
          return;
        }
        started = true;
        const head = JSON.parse(new TextDecoder().decode(message.data)) as Header;
        const status = head.status ?? 502;
        const ok = status >= 200 && status < 300;
        resolve(new Response(ok ? body : null, { status, headers: head.type ? { 'content-type': head.type } : {} }));
        if (!ok) {
          end();
        }
      };
    });
  }

  /** A new data channel on the connection, which is opened first if needed. */
  async channel(label: string, pipe?: Pipe): Promise<RTCDataChannel> {
    await this.connect();
    const channel = this.pc!.createDataChannel(label);
    channel.binaryType = 'arraybuffer';
    if (pipe) {
      this.pipes.add(pipe);
      channel.addEventListener('close', () => this.pipes.delete(pipe));
    }
    return channel;
  }

  /** Stops a pipe from being told about the end of the connection, when it ended by itself. */
  forget(pipe: Pipe): void {
    this.pipes.delete(pipe);
  }

  private async open(): Promise<void> {
    const host = loadHost();
    if (!host) {
      throw new LinkError('unpaired');
    }
    this.setState('connecting');
    this.watch();
    const pc = new RTCPeerConnection({ iceServers: await this.ice() });
    const rpc = pc.createDataChannel('rpc');
    rpc.binaryType = 'arraybuffer';
    const scheme = location.protocol === 'https:' ? 'wss' : 'ws';
    const signal = new WebSocket(`${scheme}://${location.host}/signal/${await roomOf(host.key)}?role=phone`);
    try {
      await this.introduce(pc, rpc, signal, host.key);
    } catch (error) {
      signal.onclose = null;
      signal.close();
      pc.close();
      this.setState('idle');
      throw error instanceof LinkError ? error : new LinkError('unreachable');
    }
    signal.onclose = signal.onmessage = null;
    signal.close();

    this.pc = pc;
    this.rpc = rpc;
    this.lastHeard = performance.now();
    const reassembler = new Reassembler(MAX_MESSAGE);
    rpc.onmessage = (event: MessageEvent<ArrayBuffer>) => {
      try {
        const message = reassembler.add(new Uint8Array(event.data));
        if (message) {
          this.onRpc(message.data);
        }
      } catch {
        this.drop(pc);
      }
    };
    rpc.onclose = () => this.drop(pc);
    pc.onconnectionstatechange = () => {
      if (pc.connectionState === 'failed' || pc.connectionState === 'closed') {
        this.drop(pc);
      }
    };
    this.setState('connected');
    void this.findKind(pc);
    try {
      await this.call({ method: 'AUTH', token: host.device ?? '' });
    } catch {
      throw new LinkError('unreachable');
    }
  }

  /** Offer, signed answer and candidates through the room of the PC, until the first data channel opens. */
  private introduce(pc: RTCPeerConnection, rpc: RTCDataChannel, signal: WebSocket, key: string): Promise<void> {
    return new Promise((resolve, reject) => {
      const timer = setTimeout(() => fail('unreachable'), CONNECT_MS);
      const early: RTCIceCandidateInit[] = [];
      let answered = false;
      const fail = (problem: LinkProblem) => {
        clearTimeout(timer);
        reject(new LinkError(problem));
      };
      const send = (message: SignalMessage) => {
        if (signal.readyState === WebSocket.OPEN) {
          signal.send(JSON.stringify(message));
        }
      };
      pc.onicecandidate = (event) => {
        if (event.candidate?.candidate) {
          send({ type: 'candidate', candidate: event.candidate.candidate, mid: event.candidate.sdpMid ?? '0' });
        }
      };
      pc.onconnectionstatechange = () => {
        if (pc.connectionState === 'failed') {
          fail('unreachable');
        }
      };
      signal.onclose = () => fail('unreachable');
      signal.onmessage = async (event: MessageEvent<string>) => {
        const message = JSON.parse(event.data) as SignalMessage;
        try {
          switch (message.type) {
            case 'hello':
              if (!message.online) {
                fail('offline');
                return;
              }
              await pc.setLocalDescription();
              send({ type: 'offer', sdp: pc.localDescription!.sdp });
              break;
            case 'host':
              if (!message.online) {
                fail('offline');
              }
              break;
            case 'answer':
              if (!message.sdp || !message.signature || !(await signedByHost(key, message.sdp, message.signature))) {
                fail('identity');
                return;
              }
              await pc.setRemoteDescription({ type: 'answer', sdp: message.sdp });
              answered = true;
              for (const candidate of early.splice(0)) {
                await pc.addIceCandidate(candidate).catch(() => undefined);
              }
              break;
            case 'candidate': {
              const candidate = { candidate: message.candidate, sdpMid: message.mid ?? '0' };
              if (answered) {
                await pc.addIceCandidate(candidate).catch(() => undefined);
              } else {
                early.push(candidate);
              }
              break;
            }
            case 'error':
              fail('unreachable');
              break;
          }
        } catch {
          fail('unreachable');
        }
      };
      rpc.onopen = () => {
        clearTimeout(timer);
        resolve();
      };
    });
  }

  private async ice(): Promise<RTCIceServer[]> {
    if (!this.iceServers) {
      try {
        const response = await fetch('/ice', { cache: 'no-store', signal: AbortSignal.timeout(4000) });
        this.iceServers = ((await response.json()) as { iceServers: RTCIceServer[] }).iceServers;
      } catch {
        return FALLBACK_ICE;
      }
    }
    return this.iceServers;
  }

  private call(header: Header, body = new Uint8Array(), signal?: AbortSignal): Promise<{ header: Header; body: Uint8Array<ArrayBuffer> }> {
    const rpc = this.rpc;
    if (!rpc || rpc.readyState !== 'open') {
      return Promise.reject(new LinkError('unreachable'));
    }
    const id = this.nextId++;
    return new Promise((resolve, reject) => {
      const timer = setTimeout(() => finish(new LinkError('unreachable')), REQUEST_MS);
      const finish = (error: Error | null, reply?: { header: Header; body: Uint8Array<ArrayBuffer> }) => {
        clearTimeout(timer);
        this.pending.delete(id);
        if (error) {
          reject(error);
        } else {
          resolve(reply!);
        }
      };
      signal?.addEventListener('abort', () => finish(new DOMException('Aborted', 'AbortError')));
      this.pending.set(id, { resolve: (reply) => finish(null, reply), reject: (error) => finish(error) });
      this.send(rpc, encodeEnvelope({ ...header, id }, body));
    });
  }

  private send(channel: RTCDataChannel, message: Uint8Array<ArrayBuffer>): void {
    try {
      for (const fragment of split(message, false)) {
        channel.send(fragment);
      }
    } catch {
      // Closed: the drop that follows rejects what was waiting.
    }
  }

  private onRpc(message: Uint8Array<ArrayBuffer>): void {
    this.lastHeard = performance.now();
    const { header, body } = decodeEnvelope<Header>(message);
    if (header.method === 'PING' && this.rpc) {
      this.send(this.rpc, encodeEnvelope({ method: 'PONG' }));
    } else if (header.id !== undefined) {
      this.pending.get(header.id)?.resolve({ header, body });
    }
  }

  private drop(pc: RTCPeerConnection): void {
    if (this.pc !== pc) {
      pc.close();
      return;
    }
    this.pc = null;
    this.rpc = null;
    pc.close();
    for (const { reject } of [...this.pending.values()]) {
      reject(new LinkError('unreachable'));
    }
    for (const pipe of [...this.pipes]) {
      pipe.abort();
    }
    this.pipes.clear();
    this.kind = 'unknown';
    this.setState('idle');
  }

  /** A connection that went silent is dead, even if nobody said so: a phone that loses the signal closes nothing. */
  private watch(): void {
    if (this.watching) {
      return;
    }
    this.watching = true;
    const check = (limit: number) => {
      if (this.pc && this.state === 'connected' && performance.now() - this.lastHeard > limit) {
        this.drop(this.pc);
      }
    };
    setInterval(() => check(SILENCE_MS), 2000);
    // Closing the app closes the connection properly, so the PC knows at once instead of after its silence.
    addEventListener('pagehide', (event) => {
      if (!event.persisted && this.pc) {
        this.drop(this.pc);
      }
    });
    document.addEventListener('visibilitychange', () => {
      if (document.visibilityState === 'visible') {
        check(SILENCE_WHEN_BACK_MS);
      }
    });
  }

  /** Direct or through a relay, from the pair of candidates that the connection chose. */
  private async findKind(pc: RTCPeerConnection): Promise<void> {
    for (let attempt = 0; attempt < 5 && this.pc === pc; attempt++) {
      const stats = await pc.getStats();
      let pairId: string | undefined;
      stats.forEach((report: { type: string; selectedCandidatePairId?: string }) => {
        if (report.type === 'transport' && report.selectedCandidatePairId) {
          pairId = report.selectedCandidatePairId;
        }
      });
      const pair = pairId ? (stats.get(pairId) as { localCandidateId: string; remoteCandidateId: string } | undefined) : undefined;
      if (pair) {
        const types = [stats.get(pair.localCandidateId), stats.get(pair.remoteCandidateId)].map((c: { candidateType?: string } | undefined) => c?.candidateType);
        this.kind = types.includes('relay') ? 'relay' : 'direct';
        this.notify();
        return;
      }
      await new Promise((done) => setTimeout(done, 1000));
    }
  }

  private setState(state: HostLink['state']): void {
    this.state = state;
    this.notify();
  }

  private notify(): void {
    for (const listener of this.listeners) {
      listener();
    }
  }
}

/** A WebSocket that goes through the connection to the PC, with the same interface the app used. */
export class TunnelSocket {
  static readonly CONNECTING = 0;
  static readonly OPEN = 1;
  static readonly CLOSED = 3;

  readyState: number = TunnelSocket.CONNECTING;
  binaryType: BinaryType = 'arraybuffer';
  onopen: ((event: Event) => void) | null = null;
  onmessage: ((event: MessageEvent) => void) | null = null;
  onclose: ((event: Event) => void) | null = null;

  private channel: RTCDataChannel | null = null;
  private readonly pipe: Pipe = { abort: () => this.ended() };

  constructor(link: HostLink, path: string) {
    void this.open(link, path);
  }

  send(data: string | ArrayBuffer | Uint8Array<ArrayBuffer>): void {
    if (this.readyState !== TunnelSocket.OPEN || !this.channel || this.channel.readyState !== 'open') {
      return;
    }
    const text = typeof data === 'string';
    const bytes = text ? new TextEncoder().encode(data) : data instanceof Uint8Array ? data : new Uint8Array(data);
    try {
      for (const fragment of split(bytes, text)) {
        this.channel.send(fragment);
      }
    } catch {
      this.close();
    }
  }

  close(): void {
    this.channel?.close();
    this.ended();
  }

  private async open(link: HostLink, path: string): Promise<void> {
    let channel: RTCDataChannel;
    try {
      channel = await link.channel(`ws ${path}`, this.pipe);
    } catch {
      this.ended();
      return;
    }
    if (this.readyState === TunnelSocket.CLOSED) {
      channel.close();
      return;
    }
    this.channel = channel;
    const reassembler = new Reassembler(MAX_MESSAGE);
    channel.onclose = () => this.ended();
    channel.onmessage = (event: MessageEvent<ArrayBuffer>) => {
      let message;
      try {
        message = reassembler.add(new Uint8Array(event.data));
      } catch {
        this.close();
        return;
      }
      if (!message || this.readyState === TunnelSocket.CLOSED) {
        return;
      }
      if (this.readyState === TunnelSocket.CONNECTING) {
        const head = JSON.parse(new TextDecoder().decode(message.data)) as Header;
        if (head.status === 101) {
          this.readyState = TunnelSocket.OPEN;
          this.onopen?.(new Event('open'));
        } else {
          this.close();
        }
        return;
      }
      const data = message.text ? new TextDecoder().decode(message.data) : message.data.slice().buffer;
      this.onmessage?.(new MessageEvent('message', { data }));
    };
  }

  private ended(): void {
    if (this.readyState === TunnelSocket.CLOSED) {
      return;
    }
    this.readyState = TunnelSocket.CLOSED;
    this.onclose?.(new Event('close'));
  }
}

export const link = new HostLink();
