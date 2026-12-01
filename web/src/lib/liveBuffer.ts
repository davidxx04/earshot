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
 * The position at the target from live, if playback is further behind. Used while paused, so playing again starts with the least
 * delay and the buffer does not grow, and after a command, so its effect is heard sooner. Null if it is already there.
 */
export function towardsLive(currentTime: number, bufferedEnd: number, target: number): number | null {
  const live = bufferedEnd - target;
  return live - currentTime > MIN_MOVE_SECONDS ? live : null;
}

/** Seconds that each stall adds to the target. */
export const STALL_STEP_SECONDS = 0.25;

/**
 * The delay the phone aims for. It starts small, and each stall raises it a little, up to the safe value of the quality: a good
 * network gets little delay, and a bad one stops stalling.
 */
export class DelayTarget {
  private seconds: number;

  constructor(
    low: number,
    private readonly high: number,
  ) {
    this.seconds = low;
  }

  get value(): number {
    return this.seconds;
  }

  onStall(): void {
    this.seconds = Math.min(this.high, this.seconds + STALL_STEP_SECONDS);
  }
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
