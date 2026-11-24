/** Measures the real kbps of the stream over the last seconds. */
export class Throughput {
  private samples: { at: number; bytes: number }[] = [];

  constructor(private readonly windowMs = 10_000) {}

  add(bytes: number, now: number): void {
    this.samples.push({ at: now, bytes });
    this.trim(now);
  }

  /** Null until there is enough to say something sensible. */
  kbps(now: number): number | null {
    this.trim(now);
    const first = this.samples[0];
    if (!first || now - first.at < 2000) {
      return null;
    }
    // The first sample marks the start of the interval. Its own bytes arrived before it.
    const bytes = this.samples.slice(1).reduce((sum, sample) => sum + sample.bytes, 0);
    return (bytes * 8) / (now - first.at);
  }

  reset(): void {
    this.samples = [];
  }

  private trim(now: number): void {
    while (this.samples.length > 0 && now - this.samples[0]!.at > this.windowMs) {
      this.samples.shift();
    }
  }
}
