import type { MediaSnapshot } from '../lib/types';

export interface MediaSessionActions {
  play(): void;
  pause(): void;
  next(): void;
  previous(): void;
  seek(seconds: number): void;
}

/**
 * Keeps the notification, the lock screen and the buttons of the headphones in sync with the player of the PC.
 * `playbackState` follows the player and not the <audio> element, which never stops.
 */
export function updateMediaSession(
  media: MediaSnapshot,
  playing: boolean,
  position: number | null,
  artwork: { url: string; type: string } | null,
  actions: MediaSessionActions,
): void {
  const session = navigator.mediaSession;
  if (!session) {
    return;
  }
  session.metadata = new MediaMetadata({
    title: media.title ?? media.appName ?? 'Earshot',
    artist: media.artist ?? '',
    album: media.album ?? '',
    artwork: artwork ? [{ src: artwork.url, type: artwork.type, sizes: '512x512' }] : [],
  });
  session.playbackState = playing ? 'playing' : 'paused';

  // Play and pause are always ours. Otherwise the browser would pause the <audio> element.
  session.setActionHandler('play', actions.play);
  session.setActionHandler('pause', actions.pause);
  session.setActionHandler('nexttrack', media.can.next ? actions.next : null);
  session.setActionHandler('previoustrack', media.can.previous ? actions.previous : null);
  session.setActionHandler('seekto', media.can.seek ? (details) => actions.seek(details.seekTime ?? 0) : null);

  if (position !== null && media.durationSeconds) {
    session.setPositionState({ duration: media.durationSeconds, position: Math.min(position, media.durationSeconds), playbackRate: 1 });
  } else {
    session.setPositionState();
  }
}

export function clearMediaSession(): void {
  const session = navigator.mediaSession;
  if (session) {
    session.metadata = null;
    session.playbackState = 'none';
  }
}
