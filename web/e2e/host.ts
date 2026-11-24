import { spawn, type ChildProcess } from 'node:child_process';
import { existsSync, mkdtempSync, readdirSync, readFileSync, rmSync } from 'node:fs';
import { createServer } from 'node:net';
import { tmpdir } from 'node:os';
import { join, resolve } from 'node:path';
import { test as base, expect, type Page } from '@playwright/test';

const REPO = resolve(import.meta.dirname, '../..');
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
        ...extra,
      ],
      { env: { ...process.env, EARSHOT_FFMPEG: findFfmpeg() ?? '' }, stdio: 'ignore' },
    );
  }

  static async start(settings: HostSettings): Promise<TestHost> {
    const bridgePort = settings.bridge ? await freePort() : 0;
    const host = new TestHost(await freePort(), await freePort(), bridgePort, settings.args);
    await expect(async () => expect((await fetch(`${host.url}/health`)).ok).toBe(true)).toPass({ timeout: 20_000 });
    return host;
  }

  get url(): string {
    return `http://localhost:${this.publicPort}`;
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

  /** Opens the app already paired, through a one-time link as the QR would. With `port`, through something in between. */
  async open(page: Page, port = this.publicPort): Promise<void> {
    const link = await this.admin<{ url: string }>('POST', '/pairing/link');
    await page.goto(link.url.replace(`:${this.publicPort}/`, `:${port}/`));
    await expect(page.getByTestId('status')).toBeVisible();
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
