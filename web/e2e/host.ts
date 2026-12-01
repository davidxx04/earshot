import { spawn, type ChildProcess } from 'node:child_process';
import { existsSync, mkdtempSync, readdirSync, readFileSync, rmSync } from 'node:fs';
import { createServer } from 'node:net';
import { tmpdir } from 'node:os';
import { join, resolve } from 'node:path';
import { test as base, expect, type Page } from '@playwright/test';

const REPO = resolve(import.meta.dirname, '../..');
/** The local copy of the Worker (playwright.config.ts): it serves the app and introduces the phones to the host. */
export const APP = 'http://127.0.0.1:8799';
const EXE = process.env.EARSHOT_EXE ?? join(REPO, 'host/src/Earshot.Host/bin/Debug/net10.0-windows10.0.22621.0/Earshot.exe');

export interface HostSettings {
  args: string[];
  /** Starts the player bridge on a free port. Never on the real one. */
  bridge: boolean;
}

/** A running host in safe mode: nothing on the system changes and the player is fake. */
export class TestHost {
  private process: ChildProcess;
  private readonly data = mkdtempSync(join(tmpdir(), 'earshot-e2e-'));

  private constructor(
    readonly publicPort: number,
    readonly adminPort: number,
    readonly bridgePort: number,
    extra: string[],
  ) {
    this.process = spawn(
      EXE,
      [
        '--safe', '--no-tray', '--no-browser', '--data-dir', this.data,
        '--public-port', String(publicPort), '--admin-port', String(adminPort), '--bridge-port', String(bridgePort),
        '--signal-url', APP, ...extra,
      ],
      { env: { ...process.env, EARSHOT_FFMPEG: findFfmpeg() ?? '' }, stdio: 'ignore' },
    );
  }

  static async start(settings: HostSettings): Promise<TestHost> {
    const bridgePort = settings.bridge ? await freePort() : 0;
    const host = new TestHost(await freePort(), await freePort(), bridgePort, settings.args);
    await expect(async () => expect((await fetch(`http://127.0.0.1:${host.publicPort}/health`)).ok).toBe(true)).toPass({ timeout: 20_000 });
    await host.waitOnline();
    return host;
  }

  /** The app, which is not served by the host any more. */
  get url(): string {
    return APP;
  }

  get adminUrl(): string {
    return `http://127.0.0.1:${this.adminPort}`;
  }

  get adminToken(): string {
    return readFileSync(join(this.data, 'admin-token'), 'utf8').trim();
  }

  async admin<T = unknown>(method: string, path: string, body?: unknown): Promise<T> {
    const response = await fetch(`${this.adminUrl}/api${path}`, {
      method,
      headers: { authorization: `Bearer ${this.adminToken}`, 'content-type': 'application/json' },
      body: body === undefined ? undefined : JSON.stringify(body),
    });
    expect(response.ok, `${method} ${path}: ${response.status}`).toBe(true);
    const text = await response.text();
    return (text ? JSON.parse(text) : undefined) as T;
  }

  /** Opens the app already paired, through a one-time link as the QR would. */
  async open(page: Page): Promise<void> {
    const link = await this.admin<{ url: string }>('POST', '/pairing/link');
    await page.goto(link.url);
    // Opening the connection takes a moment more than reaching a server did.
    await expect(page.getByTestId('status')).toBeVisible({ timeout: 15_000 });
  }

  /** The signal is lost the way it is really lost: nothing is closed, everything goes silent. Only in safe mode. */
  async loseSignal(lost = true): Promise<void> {
    await this.admin('POST', `/test/signal/${lost ? 'lost' : 'back'}`);
  }

  /** The host waits in its room of the introduction server. */
  async waitOnline(): Promise<void> {
    await expect(async () => expect((await this.admin<{ peers: { online: boolean } }>('GET', '/status')).peers.online).toBe(true)).toPass({ timeout: 20_000 });
  }

  log(): string {
    const folder = join(this.data, 'logs');
    return existsSync(folder) ? readdirSync(folder).map((file) => readFileSync(join(folder, file), 'utf8')).join('\n') : '';
  }

  async stop(): Promise<void> {
    if (this.process.exitCode === null) {
      const exited = new Promise((done) => this.process.once('exit', done));
      this.process.kill();
      await exited;
    }
    rmSync(this.data, { recursive: true, force: true, maxRetries: 10, retryDelay: 200 });
  }
}

/** Every test file gets its own host. Change it with `test.use({ hostSettings: ... })`. */
export const test = base.extend<object, { hostSettings: HostSettings; host: TestHost }>({
  hostSettings: [{ args: ['--test-source', 'sine'], bridge: false }, { option: true, scope: 'worker' }],
  host: [
    async ({ hostSettings }, use) => {
      const host = await TestHost.start(hostSettings);
      await use(host);
      await host.stop();
    },
    { scope: 'worker' },
  ],
});

export { expect };

export async function freePort(): Promise<number> {
  return new Promise((done, fail) => {
    const server = createServer();
    server.once('error', fail);
    server.listen(0, '127.0.0.1', () => {
      const { port } = server.address() as { port: number };
      server.close(() => done(port));
    });
  });
}

/** FFmpeg from the environment, or a private copy in the git-ignored local folder. Otherwise the host looks for it itself. */
function findFfmpeg(): string | undefined {
  const local = join(REPO, 'local/tools/node_modules/ffmpeg-static/ffmpeg.exe');
  return process.env.EARSHOT_FFMPEG ?? (existsSync(local) ? local : undefined);
}
