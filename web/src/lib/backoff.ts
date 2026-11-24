/** Delays between reconnection attempts: 0.5 s, 1, 2, 4... up to 10 s. */
export class Backoff {
  private attempt = 0;

  constructor(
    private readonly first = 500,
    private readonly max = 10_000,
  ) {}

  /** Milliseconds to wait before the next attempt. */
  next(): number {
    return Math.min(this.first * 2 ** this.attempt++, this.max);
  }

  /** Call it when the connection works. */
  reset(): void {
    this.attempt = 0;
  }
}
