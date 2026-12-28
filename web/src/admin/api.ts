import type { MediaSnapshot } from '../lib/types';

export interface Status {
  version: string;
  hostName: string;
  safe: boolean;
  listeners: number;
  remoteView: boolean;
  streamingPaused: boolean;
  setupCompleted: boolean;
  ports: { public: number; admin: number; bridge: number | null };
  audio: { source: string | null; cable: boolean; error: string | null };
  ffmpeg: string | null;
  encoder: string | null;
  bridge: { error: string | null; connected: boolean };
  /** The Earshot extension for Spicetify. `available`: Spicetify is on this PC, so the panel can install it. */
  extension: {
    available: boolean;
    installed: boolean;
    connected: boolean;
    state: 'idle' | 'installing' | 'installed' | 'failed';
    error: string | null;
  };
  tailscale: {
    installed: boolean;
    signedIn: boolean;
    dnsName: string | null;
    httpsEnabled: boolean;
    route: number | null;
    /** Tailscale Funnel opens the route to the whole internet. */
    funnel: boolean;
    account: string | null;
    phones: { name: string; online: boolean }[];
  };
  devices: number;
  startWithWindows: boolean;
  restartPending: boolean;
  pausedByEarshot: boolean;
  media: MediaSnapshot;
}

export interface Config {
  switchOutput: boolean;
  autoLevel: boolean;
  ffmpegPath: string | null;
  autoPause: boolean;
  graceSeconds: number;
  resumeWindowHours: number;
  preventSleep: boolean;
  keepDisplayOn: boolean;
  targetProcess: string | null;
  startWithWindows: boolean;
  autoUpdate: boolean;
}

export type UpdateState = 'off' | 'idle' | 'checking' | 'upToDate' | 'downloading' | 'ready' | 'installing' | 'failed';

export interface UpdateStatus {
  current: string;
  latest: string | null;
  state: UpdateState;
  error: string | null;
  lastCheck: string | null;
  automatic: boolean;
}

export interface Device {
  id: string;
  name: string;
  pairedAt: string;
  lastSeen: string;
}

export type SetupState = 'unknown' | 'done' | 'missing' | 'running' | 'needsUser' | 'failed';

export interface SetupStep {
  id: string;
  title: string;
  plan: string;
  state: SetupState;
  message: string;
  link: string | null;
}

export interface Qr {
  url: string;
  svg: string;
}

export interface PairingLink extends Qr {
  expires: string;
  remote: boolean;
}

const TOKEN_KEY = 'earshot.admin';

/**
 * The tray opens the panel with "#code" or "#code&page": a code that works once, which is taken out of the address and traded
 * for the token. The token is kept for this tab only, so the history of the browser never holds anything that opens the panel.
 */
export async function readFragment(): Promise<string> {
  const [code, page] = location.hash.slice(1).split('&');
  if (code) {
    history.replaceState(null, '', location.pathname);
    const response = await fetch('/api/launch', {
      method: 'POST',
      cache: 'no-store',
      headers: { 'content-type': 'application/json' },
      body: JSON.stringify({ code }),
    });
    if (response.ok) {
      sessionStorage.setItem(TOKEN_KEY, ((await response.json()) as { token: string }).token);
    }
  }
  return page ?? '';
}

export class Unauthorized extends Error {}

export async function call<T = void>(method: 'GET' | 'POST' | 'PUT' | 'DELETE', path: string, body?: unknown): Promise<T> {
  const response = await fetch(`/api${path}`, {
    method,
    cache: 'no-store',
    headers: { authorization: `Bearer ${sessionStorage.getItem(TOKEN_KEY) ?? ''}`, 'content-type': 'application/json' },
    body: body === undefined ? null : JSON.stringify(body),
  });
  if (response.status === 401) {
    throw new Unauthorized();
  }
  if (!response.ok) {
    throw new Error(`${method} ${path}: ${response.status}`);
  }
  const text = await response.text();
  return (text ? JSON.parse(text) : undefined) as T;
}
