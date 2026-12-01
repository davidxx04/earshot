import { DurableObject } from 'cloudflare:workers';

/**
 * Serves the phone app and introduces phones to their PC. Each PC has a room, named after its public key. The PC stays
 * connected to its room; a phone joins it only for the few messages that open a direct WebRTC connection (offer, answer and
 * candidates), and then leaves. Nothing else goes through here: no audio, no picture, no orders.
 */
export interface Env {
  ROOMS: DurableObjectNamespace<Room>;
  ASSETS: Fetcher;
  /** Optional TURN server of Cloudflare Realtime, for networks where a direct connection is impossible. */
  TURN_KEY_ID?: string;
  TURN_KEY_TOKEN?: string;
}

const ROOM_PATH = /^\/signal\/([A-Za-z0-9_-]{22})$/;
const MAX_MESSAGE = 16_384;
const MAX_PHONES = 8;
/** How far the clock of the PC may be from the real one. */
const MAX_CLOCK_SKEW_MS = 10 * 60_000;
const STUN = [{ urls: ['stun:stun.cloudflare.com:3478', 'stun:stun.l.google.com:19302'] }];

export default {
  async fetch(request, env): Promise<Response> {
    const url = new URL(request.url);
    const room = ROOM_PATH.exec(url.pathname)?.[1];
    if (room) {
      if (request.headers.get('upgrade') !== 'websocket') {
        return new Response('Expected a WebSocket', { status: 426 });
      }
      const origin = request.headers.get('origin');
      if (origin !== null && origin !== url.origin) {
        return new Response('Forbidden', { status: 403 });
      }
      if (url.searchParams.get('role') === 'host' && !(await isOwner(room, url.searchParams))) {
        return new Response('Forbidden', { status: 403 });
      }
      return env.ROOMS.get(env.ROOMS.idFromName(room)).fetch(request);
    }
    if (url.pathname === '/ice') {
      return Response.json({ iceServers: await iceServers(env) }, { headers: { 'cache-control': 'no-store' } });
    }
    return env.ASSETS.fetch(request);
  },
} satisfies ExportedHandler<Env>;

/**
 * Only the PC that has the private key can take its room: it signs the name of the room and the time. The phone checks the
 * same key again on the answer, so a room taken by somebody else would only fail to connect.
 */
async function isOwner(room: string, params: URLSearchParams): Promise<boolean> {
  try {
    const key = fromBase64Url(params.get('key') ?? '');
    const time = Number(params.get('time'));
    const signature = fromBase64Url(params.get('sig') ?? '');
    if (!Number.isFinite(time) || Math.abs(Date.now() - time) > MAX_CLOCK_SKEW_MS) {
      return false;
    }
    if ((await roomOf(key)) !== room) {
      return false;
    }
    const publicKey = await crypto.subtle.importKey('spki', key, { name: 'ECDSA', namedCurve: 'P-256' }, false, ['verify']);
    const data = new TextEncoder().encode(`${room}:${time}`);
    return await crypto.subtle.verify({ name: 'ECDSA', hash: 'SHA-256' }, publicKey, signature, data);
  } catch {
    return false;
  }
}

/** The name of the room of a public key: the first 22 characters of its SHA-256 in base64url. */
async function roomOf(key: Uint8Array): Promise<string> {
  const hash = new Uint8Array(await crypto.subtle.digest('SHA-256', key));
  return toBase64Url(hash).slice(0, 22);
}

async function iceServers(env: Env): Promise<unknown[]> {
  if (!env.TURN_KEY_ID || !env.TURN_KEY_TOKEN) {
    return STUN;
  }
  try {
    const response = await fetch(`https://rtc.live.cloudflare.com/v1/turn/keys/${env.TURN_KEY_ID}/credentials/generate-ice-servers`, {
      method: 'POST',
      headers: { authorization: `Bearer ${env.TURN_KEY_TOKEN}`, 'content-type': 'application/json' },
      body: JSON.stringify({ ttl: 86_400 }),
    });
    if (!response.ok) {
      return STUN;
    }
    const { iceServers } = (await response.json()) as { iceServers: unknown[] };
    return [...STUN, ...iceServers];
  } catch {
    return STUN;
  }
}

interface PhoneAttachment {
  peer: string;
}

type Message = Record<string, unknown>;

/** One room: the PC (at most one socket) and the phones that are joining it right now. */
export class Room extends DurableObject<Env> {
  constructor(ctx: DurableObjectState, env: Env) {
    super(ctx, env);
    // Keeps idle sockets alive without waking the room up.
    ctx.setWebSocketAutoResponse(new WebSocketRequestResponsePair('ping', 'pong'));
  }

  async fetch(request: Request): Promise<Response> {
    const role = new URL(request.url).searchParams.get('role');
    const [client, server] = Object.values(new WebSocketPair());
    if (role === 'host') {
      for (const old of this.ctx.getWebSockets('host')) {
        old.close(4000, 'Replaced');
      }
      this.ctx.acceptWebSocket(server, ['host']);
      this.toPhones({ type: 'host', online: true });
    } else if (role === 'phone') {
      if (this.ctx.getWebSockets('phone').length >= MAX_PHONES) {
        return new Response('Too many phones', { status: 429 });
      }
      const peer = crypto.randomUUID().replaceAll('-', '').slice(0, 12);
      this.ctx.acceptWebSocket(server, ['phone', `peer:${peer}`]);
      server.serializeAttachment({ peer } satisfies PhoneAttachment);
      server.send(JSON.stringify({ type: 'hello', peer, online: this.host() !== undefined }));
    } else {
      return new Response('Unknown role', { status: 400 });
    }
    return new Response(null, { status: 101, webSocket: client });
  }

  webSocketMessage(socket: WebSocket, raw: string | ArrayBuffer): void {
    if (typeof raw !== 'string' || raw.length > MAX_MESSAGE) {
      return;
    }
    let message: Message;
    try {
      message = JSON.parse(raw) as Message;
    } catch {
      return;
    }
    if (typeof message !== 'object' || message === null) {
      return;
    }
    if (this.ctx.getTags(socket).includes('host')) {
      const { to, ...rest } = message;
      const phone = typeof to === 'string' ? this.ctx.getWebSockets(`peer:${to}`)[0] : undefined;
      phone?.send(JSON.stringify(rest));
      return;
    }
    const { peer } = socket.deserializeAttachment() as PhoneAttachment;
    const host = this.host();
    if (host) {
      host.send(JSON.stringify({ ...message, from: peer }));
    } else {
      socket.send(JSON.stringify({ type: 'host', online: false }));
    }
  }

  webSocketClose(socket: WebSocket, code: number): void {
    if (this.ctx.getTags(socket).includes('host')) {
      if (this.host(socket) === undefined) {
        this.toPhones({ type: 'host', online: false });
      }
    } else {
      const { peer } = socket.deserializeAttachment() as PhoneAttachment;
      this.host(socket)?.send(JSON.stringify({ type: 'bye', from: peer }));
    }
    try {
      socket.close(code === 1005 || code === 1006 ? 1000 : code, 'Closed');
    } catch {
      // Already closed.
    }
  }

  webSocketError(socket: WebSocket): void {
    this.webSocketClose(socket, 1011);
  }

  private host(except?: WebSocket): WebSocket | undefined {
    return this.ctx.getWebSockets('host').find((socket) => socket !== except);
  }

  private toPhones(message: Message): void {
    for (const phone of this.ctx.getWebSockets('phone')) {
      phone.send(JSON.stringify(message));
    }
  }
}

function fromBase64Url(text: string): Uint8Array {
  const base64 = text.replaceAll('-', '+').replaceAll('_', '/');
  return Uint8Array.from(atob(base64 + '='.repeat((4 - (base64.length % 4)) % 4)), (c) => c.charCodeAt(0));
}

function toBase64Url(bytes: Uint8Array): string {
  return btoa(String.fromCharCode(...bytes)).replaceAll('+', '-').replaceAll('/', '_').replace(/=+$/, '');
}
