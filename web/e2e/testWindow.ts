import { spawn, type ChildProcess } from 'node:child_process';
import { existsSync, mkdtempSync, readFileSync, rmSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join, resolve } from 'node:path';
import { expect } from '@playwright/test';

const EXE = resolve(import.meta.dirname, '../../host/tests/Earshot.TestWindow/bin/Debug/net10.0-windows10.0.22621.0/Earshot.TestWindow.exe');

export interface WindowEvent {
  e?: string;
  /** Present if the event happened outside of the target, which must never be the case. */
  sentinel?: string;
  [key: string]: unknown;
}

interface Ready extends WindowEvent {
  client: [number, number];
  controls: Record<'button' | 'text' | 'list' | 'pad', [number, number, number, number]>;
}

/** A window of our own for the remote view to look at, over a bigger one that must never receive anything. */
export class TestWindow {
  private readonly folder = mkdtempSync(join(tmpdir(), 'earshot-window-'));
  private readonly log = join(this.folder, 'events.jsonl');
  private readonly process: ChildProcess;
  private ready!: Ready;

  private constructor(args: string[]) {
    this.process = spawn(EXE, [this.log, ...args], { stdio: ['pipe', 'ignore', 'ignore'] });
  }

  static async open(...args: string[]): Promise<TestWindow> {
    const window = new TestWindow(args);
    await expect.poll(() => window.events('ready').length, { timeout: 15_000 }).toBe(1);
    window.ready = window.events('ready')[0] as Ready;
    return window;
  }

  all(): WindowEvent[] {
    if (!existsSync(this.log)) {
      return [];
    }
    return readFileSync(this.log, 'utf8')
      .split('\n')
      .filter(Boolean)
      .map((line) => JSON.parse(line) as WindowEvent);
  }

  events(name: string): WindowEvent[] {
    return this.all().filter((event) => event.e === name);
  }

  /** What arrived outside of the target window. */
  strays(): WindowEvent[] {
    return this.all().filter((event) => event.sentinel !== undefined);
  }

  /** Gives an order to the window and waits until it has obeyed. */
  async do(command: string): Promise<void> {
    const before = this.events('did').length;
    this.process.stdin!.write(`${command}\n`);
    await expect.poll(() => this.events('did').length).toBe(before + 1);
  }

  /** A point of a control, from 0 to 1 over the whole content of the window. */
  point(control: keyof Ready['controls'], x = 0.5, y = 0.5): { x: number; y: number } {
    const [left, top, width, height] = this.ready.controls[control];
    return { x: (left + width * x) / this.ready.client[0], y: (top + height * y) / this.ready.client[1] };
  }

  async close(): Promise<void> {
    if (this.process.exitCode === null) {
      const exited = new Promise((done) => this.process.once('exit', done));
      this.process.kill();
      await exited;
    }
    rmSync(this.folder, { recursive: true, force: true, maxRetries: 5, retryDelay: 100 });
  }
}
