/**
 * Notices connections that hang. When a phone loses its signal inside a VPN, nothing fails: things just stop arriving, and new
 * connections wait for minutes. The PC always has something to say every few seconds, so silence means that the connection is dead.
 */
export class SilenceWatch {
  private since: number | null = null;

  constructor(private readonly limitMs: number) {}

  /** Something arrived, or a connection has just been started. */
  heard(now: number): void {
    this.since = now;
  }

  /** There is no connection to watch. */
  stop(): void {
    this.since = null;
  }

  isDead(now: number): boolean {
    return this.since !== null && now - this.since >= this.limitMs;
  }
}
