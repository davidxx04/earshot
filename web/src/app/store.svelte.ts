import { checkSession, command, pair, selectSession, type PairResult } from '../lib/api';
import { play as playInLibrary } from '../lib/library';
import { makePalette, type Palette } from '../lib/color';
import { audioQualityFrom, isMetered, isQualitySetting, resolveVideoQuality, type QualityName, type QualitySetting } from '../lib/quality';
import { currentPosition } from '../lib/time';
import type { LibraryList, LibraryTrack, MediaSnapshot, PhoneState } from '../lib/types';
import { AudioEngine, type EngineStatus } from './audioEngine';
import { loadCover, type Cover } from './cover';
import { clearMediaSession, updateMediaSession } from './mediaSession';
import { StateSocket } from './stateSocket';

export type Screen = 'loading' | 'pairing' | 'player' | 'offline';

/** What the library screen shows: the lists of the player, the songs of one list, or a search. */
export type LibraryView = { kind: 'lists' } | { kind: 'list'; list: LibraryList } | { kind: 'search' };

/** How long the screen believes the tap of the user before believing the PC again. */
const OPTIMISTIC_MS = 2500;

const QUALITY_KEY = 'earshot.quality';
const PICTURE_KEY = 'earshot.pictureQuality';
const VERSION_KEY = 'earshot.version';
const UPDATED_NOTICE_MS = 12000;
const TOAST_MS = 2200;
/** How long the PC can be silent before the phone suggests checking Tailscale. */
const UNREACHABLE_MS = 6000;

/** The song whose menu is open: one of a list, or the one that sounds now (null until the player says which it is). */
export interface SongMenu {
  track: LibraryTrack | null;
  /** It is the song of the player screen, whose heart is the one of the player. */
  current: boolean;
}

/** Chrome on Android tells the kind of connection. Other browsers do not. */
interface NetworkInformation extends EventTarget {
  type?: string;
  saveData?: boolean;
}

function network(): NetworkInformation | undefined {
  return (navigator as Navigator & { connection?: NetworkInformation }).connection;
}

/** Something the user just did, shown before the PC confirms it. */
interface Optimistic<T> {
  value: T;
  until: number;
}

/** State of the whole app and what the user can do with it. The components only read from here and call it. */
class EarshotApp {
  screen = $state<Screen>('loading');
  online = $state(false);
  state = $state<PhoneState | null>(null);
  cover = $state<Cover | null>(null);
  engineStatus = $state<EngineStatus>('idle');
  kbps = $state<number | null>(null);
  bufferSeconds = $state(0);
  setting = $state<QualityName>(audioQualityFrom(localStorage.getItem(QUALITY_KEY)));
  pictureSetting = $state<QualitySetting>(readSetting(PICTURE_KEY));
  metered = $state(isMetered(network()?.type, network()?.saveData));
  remoteOpen = $state(false);
  library = $state<LibraryView | null>(null);
  songMenu = $state<SongMenu | null>(null);
  /** A short message at the bottom of the screen. */
  toast = $state<string | null>(null);
  /** Counts the messages, so a new one replaces the one on the screen and comes in again, even with the same text. */
  toastCount = $state(0);
  /** The help that explains how to turn Tailscale on is open. */
  helpOpen = $state(false);
  /** The PC has not answered for a while, which is most often Tailscale being off. */
  unreachable = $state(false);
  /** The PC has a new version since this phone last saw it. */
  updatedTo = $state<string | null>(null);
  /** Advances while playing, so the progress bar moves. */
  now = $state(Date.now());

  private clockOffset = 0;
  private toastTimer: ReturnType<typeof setTimeout> | undefined;
  private unreachableTimer: ReturnType<typeof setTimeout> | undefined;
  /** The user asked to listen before the PC had said what is playing. */
  private playWhenKnown = false;
  private optimisticLike = $state<Optimistic<boolean> | null>(null);
  private optimisticPlaying = $state<Optimistic<boolean> | null>(null);
  private engine!: AudioEngine;
  private connectionType = network()?.type;
  /** There is a new version of the app, waiting for a moment when nobody is listening. */
  private reloadPending = false;
  /** The music stopped because the user said so here, so there is nothing to explain. */
  private stoppedHere = $state(false);
  /** The user paused here, so the phone is silent until something plays again. */
  private held = false;
  private readonly socket = new StateSocket({
    onState: (state) => this.onState(state),
    onOnline: () => this.onOnline(),
    onOffline: () => this.onOffline(),
    onUnpaired: () => this.onUnpaired(),
  });

  readonly media = $derived<MediaSnapshot | null>(this.state && this.state.media.source !== 'none' ? this.state.media : null);
  readonly listening = $derived(this.engineStatus !== 'idle');
  readonly relayed = $derived(this.state?.connection === 'relayed');
  /** The connection is not for lossless audio. */
  readonly limited = $derived(this.metered || this.relayed);
  readonly quality = $derived<QualityName>(this.setting);
  readonly pictureQuality = $derived<QualityName>(resolveVideoQuality(this.pictureSetting, this.limited));
  readonly palette = $derived<Palette>(this.cover?.palette ?? makePalette(null));

  readonly playing = $derived.by(() => {
    const actual = this.media?.state === 'playing';
    return this.optimisticPlaying && this.optimisticPlaying.until > this.now ? this.optimisticPlaying.value : actual;
  });

  readonly lostConnection = $derived((this.state?.pausedByEarshot ?? false) && !this.stoppedHere);

  readonly liked = $derived.by(() => {
    const actual = this.media?.liked ?? false;
    return this.optimisticLike && this.optimisticLike.until > this.now ? this.optimisticLike.value : actual;
  });

  readonly position = $derived.by(() => {
    const media = this.media;
    if (!media || media.positionSeconds === null || media.positionAt === null || !media.durationSeconds) {
      return null;
    }
    return currentPosition(
      {
        position: media.positionSeconds,
        at: Date.parse(media.positionAt),
        duration: media.durationSeconds,
        playing: media.state === 'playing',
      },
      this.now + this.clockOffset,
    );
  });

  async boot(audio: HTMLAudioElement): Promise<void> {
    this.engine = new AudioEngine(audio, {
      onChange: () => this.onEngineChange(),
      onInterrupted: () => this.pause(),
      onUnauthorized: () => this.onUnpaired(),
    });
    setInterval(() => (this.now = Date.now()), 500);
    network()?.addEventListener('change', () => this.onNetworkChange());
    addEventListener('online', () => this.engine.reconnect());
    addEventListener('popstate', () => this.onHistory());
    // A reload starts on the player, so an old step of the library in the history would lead nowhere.
    if (historyLibrary()) {
      history.replaceState(null, '');
    }

    if (location.pathname === '/pair') {
      const token = location.hash.slice(1);
      history.replaceState(null, '', '/');
      if (token && (await pair({ token })) === 'ok') {
        this.enter();
        return;
      }
    }
    await this.retry();
  }

  /** Goes to the screen that corresponds to the situation. */
  async retry(): Promise<void> {
    this.screen = 'loading';
    const session = await checkSession();
    if (session === 'paired') {
      this.enter();
    } else {
      this.screen = session === 'unpaired' ? 'pairing' : 'offline';
    }
  }

  async pairWithCode(code: string): Promise<PairResult> {
    const result = await pair({ code });
    if (result === 'ok') {
      this.enter();
    }
    return result;
  }

  /** The big button: starts listening, or plays and pauses the player of the PC. */
  toggle(): void {
    if (!this.listening) {
      this.listen();
    } else if (this.playing && !this.engine.isPaused) {
      this.pause();
    } else {
      this.play();
    }
  }

  listen(): void {
    this.stoppedHere = false;
    this.held = false;
    this.engine.start(this.quality);
    this.socket.setListening(true);
    this.playWhenKnown = true;
    this.playIfAsked();
  }

  stopListening(): void {
    this.stoppedHere = true;
    this.held = false;
    this.playWhenKnown = false;
    this.engine.stop();
    this.socket.setListening(false);
    clearMediaSession();
    this.reloadIfIdle();
  }

  /** A new version is ready. Reloading would stop the music, so it waits until nobody is listening. */
  onNewVersion(): void {
    this.reloadPending = true;
    this.reloadIfIdle();
  }

  /** The stream stays open in pause, so the lock screen controls survive and playing again starts from live. */
  play(): void {
    this.held = false;
    this.engine.resume();
    this.engine.catchUp();
    this.optimisticPlaying = this.optimistic(true);
    void command('play');
    this.updateMediaSession();
  }

  /** The phone goes silent at once, without waiting for the PC: what is still in the buffer was before the pause. */
  pause(): void {
    this.held = true;
    this.applyHold();
    this.optimisticPlaying = this.optimistic(false);
    void command('pause');
    this.updateMediaSession();
  }

  next(): void {
    this.catchUp();
    void command('next');
  }

  previous(): void {
    this.catchUp();
    void command('previous');
  }

  seek(seconds: number): void {
    this.catchUp();
    void command('seek', seconds);
  }

  /** What is buffered is from before a command: skipping the extra makes its effect heard sooner. */
  catchUp(): void {
    this.engine.catchUp();
  }

  toggleShuffle(): void {
    void command('shuffle');
  }

  toggleRepeat(): void {
    void command('repeat');
  }

  toggleLike(): void {
    this.optimisticLike = this.optimistic(!this.liked);
    void command('like');
  }

  selectSession(id: string | null): void {
    void selectSession(id);
  }

  /** The back button of the phone closes the remote view, so opening it is a step in the history. */
  openRemote(): void {
    history.pushState({ remote: true }, '');
    this.remoteOpen = true;
    this.applyHold();
  }

  closeRemote(): void {
    this.remoteOpen = false;
    if ((history.state as { remote?: boolean } | null)?.remote) {
      history.back();
    }
    this.applyHold();
    this.reloadIfIdle();
  }

  /** Each screen of the library is a step in the history, so the back button of the phone goes back one. */
  openLibrary(view: LibraryView): void {
    const depth = ((history.state as { depth?: number } | null)?.depth ?? 0) + 1;
    history.pushState({ library: $state.snapshot(view), depth }, '');
    this.library = view;
  }

  /** Back to the player from any screen of the library. */
  leaveLibrary(): void {
    const depth = historyLibrary() ? ((history.state as { depth?: number } | null)?.depth ?? 1) : 0;
    if (depth > 0) {
      history.go(-depth);
    } else {
      this.library = null;
    }
  }

  /** The menu of a song: of a list, or without a song for the one that sounds now. */
  openSongMenu(track: LibraryTrack | null): void {
    this.songMenu = { track, current: track === null };
  }

  closeSongMenu(): void {
    this.songMenu = null;
  }

  openHelp(): void {
    this.helpOpen = true;
  }

  closeHelp(): void {
    this.helpOpen = false;
  }

  showToast(text: string): void {
    this.toast = text;
    this.toastCount++;
    clearTimeout(this.toastTimer);
    this.toastTimer = setTimeout(() => (this.toast = null), TOAST_MS);
  }

  closeLibrary(): void {
    if (historyLibrary()) {
      history.back();
    } else {
      this.library = null;
    }
  }

  /**
   * Plays from the library. The phone starts listening if it was not, but without the order to play that the big button sends:
   * the player is about to play anyway, and a toggle would stop it.
   */
  async playFromLibrary(list: string | null, track: string | null): Promise<void> {
    if (!this.listening) {
      this.stoppedHere = false;
      this.playWhenKnown = false;
      this.engine.start(this.quality);
      this.socket.setListening(true);
    }
    this.held = false;
    this.applyHold();
    this.catchUp();
    this.optimisticPlaying = this.optimistic(true);
    await playInLibrary(list, track);
  }

  setSetting(setting: QualityName): void {
    this.setting = setting;
    localStorage.setItem(QUALITY_KEY, setting);
    this.applyQuality();
  }

  setPictureSetting(setting: QualitySetting): void {
    this.pictureSetting = setting;
    localStorage.setItem(PICTURE_KEY, setting);
  }

  /**
   * Silent after a pause here. While the remote view is open, though, the PC is being used from here, and everything it sounds is
   * wanted (a video, for example, while the player stays paused).
   */
  private applyHold(): void {
    if (!this.listening) {
      return;
    }
    if (this.held && !this.remoteOpen) {
      this.engine.hold();
    } else {
      this.engine.resume();
    }
  }

  /** Listening also starts the player of the PC. */
  private playIfAsked(): void {
    if (!this.playWhenKnown || !this.state) {
      return;
    }
    this.playWhenKnown = false;
    if (this.media?.can.playPause && !this.playing) {
      this.play();
    }
  }

  private enter(): void {
    this.screen = 'player';
    this.socket.connect();
  }

  private optimistic<T>(value: T): Optimistic<T> {
    this.now = Date.now();
    return { value, until: this.now + OPTIMISTIC_MS };
  }

  private onState(state: PhoneState): void {
    const before = this.state?.media;
    const quality = this.quality;
    this.state = state;
    if (this.quality !== quality) {
      this.applyQuality();
    }
    this.noticeUpdate(state.version);
    this.clockOffset = Date.parse(state.now) - Date.now();
    this.now = Date.now();
    const media = state.media;
    // The tap is forgotten as soon as the PC agrees with it, or when it was about another track.
    const sameTrack = before?.title === media.title && before?.artist === media.artist;
    if (!sameTrack || media.liked === this.optimisticLike?.value) {
      this.optimisticLike = null;
    }
    if ((media.state === 'playing') === this.optimisticPlaying?.value) {
      this.optimisticPlaying = null;
    }
    // Somebody played it from somewhere else: on the PC, or in the remote view.
    if (this.held && before && before.state !== 'playing' && media.state === 'playing') {
      this.held = false;
      this.applyHold();
    }
    void this.updateCover(media.coverKey);
    this.playIfAsked();
    this.updateMediaSession();
  }

  private noticeUpdate(version: string | undefined): void {
    const known = localStorage.getItem(VERSION_KEY);
    if (!version || known === version) {
      return;
    }
    localStorage.setItem(VERSION_KEY, version);
    if (known) {
      this.updatedTo = version;
      setTimeout(() => (this.updatedTo = null), UPDATED_NOTICE_MS);
    }
  }

  private async updateCover(key: string | null): Promise<void> {
    if (key === (this.cover?.key ?? null)) {
      return;
    }
    const cover = key ? await loadCover(key) : null;
    if (key !== (this.state?.media.coverKey ?? null)) {
      return; // it changed again meanwhile
    }
    if (this.cover) {
      URL.revokeObjectURL(this.cover.url);
    }
    this.cover = cover;
    this.updateMediaSession();
  }

  private updateMediaSession(): void {
    if (!this.listening || !this.state) {
      return;
    }
    updateMediaSession(this.state.media, this.playing, this.position, this.cover, {
      play: () => this.play(),
      pause: () => this.pause(),
      next: () => this.next(),
      previous: () => this.previous(),
      seek: (seconds) => this.seek(seconds),
    });
  }

  private onOffline(): void {
    this.online = false;
    // A short cut is normal; only a long one is worth explaining.
    this.unreachableTimer ??= setTimeout(() => (this.unreachable = true), UNREACHABLE_MS);
  }

  private onOnline(): void {
    this.online = true;
    clearTimeout(this.unreachableTimer);
    this.unreachableTimer = undefined;
    this.unreachable = false;
    // If this connection works, the audio does not have to wait for its next attempt.
    if (this.engineStatus === 'reconnecting') {
      this.engine.reconnect();
    }
  }

  private onEngineChange(): void {
    const started = this.engineStatus !== 'playing' && this.engine.status === 'playing';
    this.engineStatus = this.engine.status;
    this.kbps = this.engine.kbps;
    this.bufferSeconds = this.engine.bufferSeconds;
    if (started) {
      this.updateMediaSession();
    }
  }

  private onNetworkChange(): void {
    this.metered = isMetered(network()?.type, network()?.saveData);
    this.applyQuality();
    // This event also comes with every change of speed. Only another kind of network means that the old connection is dead.
    const type = network()?.type;
    if (type !== this.connectionType) {
      this.connectionType = type;
      this.engine.reconnect();
    }
  }

  private onHistory(): void {
    this.remoteOpen = false;
    this.library = historyLibrary();
  }

  private reloadIfIdle(): void {
    if (this.reloadPending && !this.listening && !this.remoteOpen) {
      location.reload();
    }
  }

  private applyQuality(): void {
    if (this.listening) {
      this.engine.setQuality(this.quality);
    }
  }

  private onUnpaired(): void {
    this.stopListening();
    this.socket.stop();
    this.remoteOpen = false;
    this.library = null;
    this.songMenu = null;
    this.screen = 'pairing';
  }
}

function historyLibrary(): LibraryView | null {
  return (history.state as { library?: LibraryView } | null)?.library ?? null;
}

function readSetting(key: string): QualitySetting {
  const saved = localStorage.getItem(key);
  return isQualitySetting(saved) ? saved : 'auto';
}

export const app = new EarshotApp();
