import { once } from 'node:events';
import WebSocket from 'ws';

/**
 * A player that speaks WebNowPlaying, as the real integrations do: it waits for the handshake, sends only the keys that
 * changed, and obeys at once.
 */
export class FakePlayer {
  readonly orders: string[] = [];
  /** When true it receives orders but does not obey them. */
  stubborn = false;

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

  private constructor(private readonly socket: WebSocket) {
    socket.on('message', (data) => this.onMessage(String(data)));
  }

  static async connect(port: number): Promise<FakePlayer> {
    const socket = new WebSocket(`ws://127.0.0.1:${port}/`);
    const player = new FakePlayer(socket);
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

  private sendChanges(): void {
    for (const [key, value] of Object.entries(this.state)) {
      if (this.sent.get(key) !== value) {
        this.sent.set(key, value);
        this.socket.send(`${key} ${value}`);
      }
    }
  }
}
