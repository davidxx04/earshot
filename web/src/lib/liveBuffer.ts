/**
 * Seconds of delay over the target that are put up with before jumping back to live. A stall adds its length to the delay, and a jump
 * is heard, so not for little.
 */
export const MAX_EXTRA_SECONDS = 3;

/** Smaller moves are not worth a seek. */
const MIN_MOVE_SECONDS = 0.25;

/** Seconds without progress after which the stream is considered dead. */
export const STALL_SECONDS = 5;

/**
 * If playback has fallen too far behind, returns the position to jump to. Otherwise null.
 * `bufferedEnd` is the newest audio received, so the distance to it is how far behind live we are.
 */
export function jumpToLive(currentTime: number, bufferedEnd: number, target: number): number | null {
  return bufferedEnd - currentTime > target + MAX_EXTRA_SECONDS ? bufferedEnd - target : null;
}

/**
 * While paused nothing is heard, so the position stays at the target from live: playing again starts with the least delay possible,
 * and the buffer does not grow. Null if it is already there.
 */
export function liveWhilePaused(currentTime: number, bufferedEnd: number, target: number): number | null {
  const live = bufferedEnd - target;
  return live - currentTime > MIN_MOVE_SECONDS ? live : null;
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
