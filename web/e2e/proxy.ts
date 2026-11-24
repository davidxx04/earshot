import { createServer, connect, type Server, type Socket } from 'node:net';

/**
 * Sits between the phone and the PC, as the VPN does, and can lose the signal the way it is really lost: nothing is closed and nothing
 * fails. What was open goes silent, and new connections are accepted but never answered.
 */
export class FlakyProxy {
  private readonly server: Server;
  private readonly pairs = new Set<{ client: Socket; host: Socket | null; dead: boolean }>();
  private lost = false;

  private constructor(private readonly target: number) {
    this.server = createServer((client) => this.accept(client));
  }

  static async start(target: number): Promise<FlakyProxy> {
    const proxy = new FlakyProxy(target);
    await new Promise<void>((done) => proxy.server.listen(0, '127.0.0.1', done));
    return proxy;
  }

  get port(): number {
    return (this.server.address() as { port: number }).port;
  }

  loseSignal(): void {
    this.lost = true;
    for (const pair of this.pairs) {
      pair.dead = true;
    }
  }

  /** New connections work. The ones that were silent stay silent for ever. */
  recoverSignal(): void {
    this.lost = false;
  }

  async stop(): Promise<void> {
    for (const pair of this.pairs) {
      pair.client.destroy();
      pair.host?.destroy();
    }
    await new Promise((done) => this.server.close(done));
  }

  private accept(client: Socket): void {
    const host = this.lost ? null : connect(this.target, '127.0.0.1');
    const pair = { client, host, dead: this.lost };
    this.pairs.add(pair);
    client.on('data', (data) => {
      if (!pair.dead) {
        host?.write(data);
      }
    });
    host?.on('data', (data) => {
      if (!pair.dead) {
        client.write(data);
      }
    });
    client.on('error', () => undefined);
    client.on('close', () => {
      if (!pair.dead) {
        host?.destroy();
      }
    });
    host?.on('error', () => undefined);
    host?.on('close', () => {
      if (!pair.dead) {
        client.destroy();
      }
    });
  }
}
