/** Shapes of the JSON the host sends. They mirror MediaModels.cs and StateHub.cs. */

export type PlaybackState = 'stopped' | 'paused' | 'playing';
export type RepeatMode = 'none' | 'all' | 'one';

export interface MediaCapabilities {
  playPause: boolean;
  next: boolean;
  previous: boolean;
  seek: boolean;
  shuffle: boolean;
  repeat: boolean;
  volume: boolean;
  like: boolean;
}

export interface MediaSnapshot {
  source: 'bridge' | 'system' | 'fake' | 'none';
  appName: string | null;
  title: string | null;
  artist: string | null;
  album: string | null;
  coverKey: string | null;
  state: PlaybackState;
  positionSeconds: number | null;
  positionAt: string | null;
  durationSeconds: number | null;
  volume: number | null;
  shuffle: boolean | null;
  repeat: RepeatMode | null;
  liked: boolean | null;
  can: MediaCapabilities;
}

export interface MediaSessionInfo {
  id: string;
  name: string;
  selected: boolean;
}

/** Direct is straight from the PC to the phone. Relayed goes through a server of Tailscale, and it is slower. */
export type ConnectionKind = 'unknown' | 'direct' | 'relayed';

export interface PhoneState {
  type: 'state';
  media: MediaSnapshot;
  sessions: MediaSessionInfo[];
  audio: { loopback: boolean; error: string | null; streamingPaused: boolean; listeners: number };
  pausedByEarshot: boolean;
  remoteViewActive: boolean;
  hostName: string;
  now: string;
  connection: ConnectionKind;
  restartPending: boolean;
}

export interface WindowInfo {
  id: string;
  processName: string;
  title: string;
  selected: boolean;
}
