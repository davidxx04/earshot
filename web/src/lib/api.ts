import { LinkError, link, TunnelSocket } from './tunnel/link';
import type { WindowInfo } from './types';

/** Identifies this page among the ones a phone may have open. New on every load. */
export const clientId = crypto.randomUUID().replaceAll('-', '');

export type SessionCheck = 'paired' | 'unpaired' | 'unreachable';

/** Asks the PC whether this phone is paired. */
export async function checkSession(): Promise<SessionCheck> {
  try {
    const response = await link.fetch('/api/session', { signal: AbortSignal.timeout(20_000) });
    if (response.ok) {
      return 'paired';
    }
    return response.status === 401 ? 'unpaired' : 'unreachable';
  } catch (error) {
    return error instanceof LinkError && error.problem === 'unpaired' ? 'unpaired' : 'unreachable';
  }
}

export type PairResult = 'ok' | 'rejected' | 'tooMany' | 'unreachable';

export async function pair(secret: { token?: string; code?: string }): Promise<PairResult> {
  try {
    const response = await post('/api/pair', { ...secret, name: deviceName() });
    if (response.ok) {
      return 'ok';
    }
    return response.status === 429 ? 'tooMany' : 'rejected';
  } catch {
    return 'unreachable';
  }
}

/** Sends an order to the player. Errors are ignored: the state that comes back tells what really happened. */
export async function command(name: string, value?: number): Promise<void> {
  try {
    await post(`/api/media/${name}`, value === undefined ? {} : { value });
  } catch {
    // Not reachable right now. The connection indicator already says so.
  }
}

export async function selectSession(id: string | null): Promise<void> {
  try {
    await post('/api/media/select', { id });
  } catch {
    // Same as above.
  }
}

export async function listWindows(): Promise<WindowInfo[]> {
  const response = await link.fetch('/api/remote/windows');
  return response.ok ? ((await response.json()) as WindowInfo[]) : [];
}

/** A WebSocket of the PC, through the connection to it. */
export function openSocket(path: string): TunnelSocket {
  return new TunnelSocket(link, path);
}

/** Something of the PC as a local address, for an image. Null if it is not available. */
export async function loadBlob(path: string): Promise<Blob | null> {
  try {
    const response = await link.fetch(path);
    return response.ok ? await response.blob() : null;
  } catch {
    return null;
  }
}

function post(path: string, body: unknown): Promise<Response> {
  return link.fetch(path, { method: 'POST', body: JSON.stringify(body) });
}

/** Something to recognize the phone by in the list of paired devices. */
function deviceName(): string {
  const agent = navigator.userAgent;
  const model = /Android [\d.]+; ([^;)]+)/.exec(agent)?.[1];
  if (model && model !== 'K') {
    return model;
  }
  return /Android/.test(agent) ? 'Android phone' : /iPhone/.test(agent) ? 'iPhone' : 'Browser';
}
