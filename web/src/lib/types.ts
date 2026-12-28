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
  /** The player can show its lists, search, and play, queue or like any song. */
  library: boolean;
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
  /** Version of Earshot on the PC. */
  version: string;
  /** Media apps that have played on the PC, most recent first. Only sent while none is open. */
  players?: PlayerApp[];
  /** The Earshot extension for Spicetify is installed or connected, so the phone stops suggesting it. */
  playerExtension?: boolean;
}

export interface PlayerApp {
  id: string;
  name: string;
}

export interface WindowInfo {
  id: string;
  processName: string;
  title: string;
  selected: boolean;
}

/** A list of songs in the player. `image` is a key for /api/library/picture. */
export interface LibraryList {
  id: string;
  name: string;
  image: string | null;
  count: number | null;
  /** Songs can be added to it. Null if the player does not say. */
  editable?: boolean | null;
}

export interface LibraryTrack {
  id: string;
  title: string;
  artist: string | null;
  album: string | null;
  image: string | null;
  duration: number | null;
  liked: boolean | null;
}

/** Part of the songs of a list, or the results of a search. */
export interface LibraryPage {
  name: string | null;
  image: string | null;
  total: number | null;
  items: LibraryTrack[];
}
