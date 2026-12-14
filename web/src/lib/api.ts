import type { WindowInfo } from './types';

/** Identifies this page among the ones a phone may have open. New on every load. */
export const clientId = crypto.randomUUID().replaceAll('-', '');

export type SessionCheck = 'paired' | 'unpaired' | 'unreachable';

/** Asks the PC whether this phone is paired. */
export async function checkSession(): Promise<SessionCheck> {
  try {
    const response = await fetch('/api/session', { cache: 'no-store', signal: AbortSignal.timeout(8000) });
    if (response.ok) {
      return 'paired';
    }
    return response.status === 401 ? 'unpaired' : 'unreachable';
  } catch {
    return 'unreachable';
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

/** Opens on the PC a media app that has played there. False if it could not. */
export async function openPlayer(id: string): Promise<boolean> {
  try {
    return (await post('/api/players/open', { id })).ok;
  } catch {
    return false;
  }
}

export async function listWindows(): Promise<WindowInfo[]> {
  const response = await fetch('/api/remote/windows', { cache: 'no-store' });
  return response.ok ? ((await response.json()) as WindowInfo[]) : [];
}

export function socketUrl(path: string): string {
  const scheme = location.protocol === 'https:' ? 'wss' : 'ws';
  return `${scheme}://${location.host}${path}`;
}

function post(path: string, body: unknown): Promise<Response> {
  return fetch(path, {
    method: 'POST',
    headers: { 'content-type': 'application/json' },
    body: JSON.stringify(body),
    // Orders can be sent from the lock screen, when the page may be about to be suspended.
    keepalive: true,
  });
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
