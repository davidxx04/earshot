/** Seconds behind the end of the buffer at which the phone jumps back to live. */
export const MAX_LAG_SECONDS = 8;

/** Seconds without progress after which the stream is considered dead. */
export const STALL_SECONDS = 5;

/**
 * If playback has fallen too far behind, returns the position to jump to. Otherwise null.
 * `bufferedEnd` is the newest audio received, so the distance to it is how far behind live we are.
 */
export function jumpToLive(currentTime: number, bufferedEnd: number, target: number): number | null {
  return bufferedEnd - currentTime > MAX_LAG_SECONDS ? bufferedEnd - target : null;
}

/** Notices when currentTime stops advancing. */
export class StallDetector {
  private lastTime = -1;
  private lastProgress = 0;

  reset(now: number): void {
    this.lastTime = -1;
    this.lastProgress = now;
  }

  /** Returns true if there has been no progress for too long. `now` is in milliseconds. */
  check(currentTime: number, now: number): boolean {
    if (currentTime !== this.lastTime) {
      this.lastTime = currentTime;
      this.lastProgress = now;
      return false;
    }
    return now - this.lastProgress >= STALL_SECONDS * 1000;
  }
}
