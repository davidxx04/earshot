import { once } from 'node:events';
import WebSocket from 'ws';

interface Song {
  id: string;
  title: string;
  artist: string;
}

const SONGS: Song[] = [
  { id: 'track:1', title: 'Paper Lanterns', artist: 'Ida Solberg' },
  { id: 'track:2', title: 'Salt on the Window', artist: 'Marea Baja' },
  { id: 'track:3', title: 'Copper Moon', artist: 'Ida Solberg' },
];

/** A long list, to see that it arrives page by page. */
const LONG: Song[] = Array.from({ length: 250 }, (_, i) => ({ id: `long:${i + 1}`, title: `Song number ${i + 1}`, artist: 'Choir' }));

/**
 * A player that speaks WebNowPlaying, as the real integrations do: it waits for the handshake, sends only the keys that
 * changed, and obeys at once. With `library`, it also answers about its lists, as Earshot's extension of the protocol says.
 */
export class FakePlayer {
  readonly orders: string[] = [];
  /** Requests about the library, as they came. */
  readonly asks: Record<string, unknown>[] = [];
  readonly queued: string[] = [];
  /** Songs added to lists, as "list track". */
  readonly added: string[] = [];
  readonly liked = new Set(['track:2']);
  /** When true it receives orders but does not obey them. */
  stubborn = false;
  /** When true it does not answer requests about the library. */
  silent = false;

  private handshake = false;
  private readonly sent = new Map<string, string>();
  readonly state: Record<string, string> = {
    PLAYER: 'Test player',
    STATE: 'PAUSED',
    TITLE: 'Paper Lanterns',
    ARTIST: 'Ida Solberg',
    ALBUM: 'Small Fires',
    COVER: '',
    DURATION: '3:20',
    POSITION: '0:10',
    VOLUME: '80',
    RATING: '0',
    REPEAT: 'NONE',
    SHUFFLE: 'false',
  };

  private constructor(
    private readonly socket: WebSocket,
    private readonly library: boolean,
  ) {
    socket.on('message', (data) => this.onMessage(String(data)));
  }

  static async connect(port: number, options: { library?: boolean } = {}): Promise<FakePlayer> {
    const socket = new WebSocket(`ws://127.0.0.1:${port}/`);
    const player = new FakePlayer(socket, options.library ?? false);
    await once(socket, 'open');
    return player;
  }

  set(key: string, value: string): void {
    this.state[key] = value;
    this.sendChanges();
  }

  close(): void {
    this.socket.close();
  }

  private onMessage(message: string): void {
    if (!this.handshake) {
      this.handshake = message === `ADAPTER_VERSION ${message.split(';')[0]!.split(' ')[1]};WNPRLIB_REVISION 1`;
      if (this.handshake && this.library) {
        this.socket.send('LIBRARY 1');
      }
    } else if (message.startsWith('LIBRARY_ASK ')) {
      this.answer(JSON.parse(message.slice('LIBRARY_ASK '.length)) as Record<string, unknown>);
    } else {
      this.orders.push(message);
      if (!this.stubborn) {
        this.obey(message);
      }
    }
    this.sendChanges();
  }

  private obey(message: string): void {
    const [order, value = ''] = message.split(' ');
    const s = this.state;
    switch (order) {
      case 'TOGGLE_PLAYING':
        s.STATE = s.STATE === 'PLAYING' ? 'PAUSED' : 'PLAYING';
        break;
      case 'NEXT':
        s.TITLE = 'Salt on the Window';
        s.ARTIST = 'Marea Baja';
        s.RATING = '0';
        break;
      case 'PREVIOUS':
        s.TITLE = 'Paper Lanterns';
        s.ARTIST = 'Ida Solberg';
        break;
      case 'SET_POSITION': {
        const seconds = Math.round(Number(value.split(':')[1]!.replace(',', '.')) * 200);
        s.POSITION = `${Math.floor(seconds / 60)}:${String(seconds % 60).padStart(2, '0')}`;
        break;
      }
      case 'SET_VOLUME':
        s.VOLUME = value;
        break;
      case 'TOGGLE_REPEAT':
        s.REPEAT = s.REPEAT === 'NONE' ? 'ALL' : s.REPEAT === 'ALL' ? 'ONE' : 'NONE';
        break;
      case 'TOGGLE_SHUFFLE':
        s.SHUFFLE = s.SHUFFLE === 'true' ? 'false' : 'true';
        break;
      case 'TOGGLE_THUMBS_UP':
        s.RATING = s.RATING === '5' ? '0' : '5';
        break;
    }
  }

  private answer(ask: Record<string, unknown>): void {
    this.asks.push(ask);
    if (this.silent) {
      return;
    }
    const answer: Record<string, unknown> = { id: ask.id };
    const tracks = (songs: Song[]) => songs.map((s) => ({ ...s, duration: 200, liked: this.liked.has(s.id) }));
    switch (ask.op) {
      case 'lists':
        answer.items = [
          { id: 'list:liked', name: 'Liked songs', count: this.liked.size, editable: false },
          { id: 'list:1', name: 'Road Trip', count: SONGS.length, editable: true },
          { id: 'list:long', name: 'Long one', count: LONG.length, editable: false },
        ];
        break;
      case 'tracks': {
        const songs = ask.list === 'list:long' ? LONG : SONGS;
        const offset = ask.offset as number;
        answer.name = ask.list === 'list:long' ? 'Long one' : 'Road Trip';
        answer.total = songs.length;
        answer.items = tracks(songs.slice(offset, offset + (ask.limit as number)));
        break;
      }
      case 'search':
        answer.items = tracks(SONGS.filter((s) => s.title.toLowerCase().includes(String(ask.query).toLowerCase())));
        break;
      case 'play': {
        const song = [...SONGS, ...LONG].find((s) => s.id === ask.track) ?? SONGS[0]!;
        this.state.TITLE = song.title;
        this.state.ARTIST = song.artist;
        this.state.STATE = 'PLAYING';
        break;
      }
      case 'queue':
        this.queued.push(String(ask.track));
        break;
      case 'add':
        this.added.push(`${String(ask.list)} ${String(ask.track)}`);
        break;
      case 'now': {
        const song = [...SONGS, ...LONG].find((s) => s.title === this.state.TITLE);
        answer.item = song ? tracks([song])[0] : null;
        break;
      }
      case 'like':
        if (ask.liked) {
          this.liked.add(String(ask.track));
        } else {
          this.liked.delete(String(ask.track));
        }
        answer.liked = this.liked.has(String(ask.track));
        break;
    }
    this.socket.send(`LIBRARY_RESULT ${JSON.stringify(answer)}`);
  }

  private sendChanges(): void {
    for (const [key, value] of Object.entries(this.state)) {
      if (this.sent.get(key) !== value) {
        this.sent.set(key, value);
        this.socket.send(`${key} ${value}`);
      }
    }
  }
}
