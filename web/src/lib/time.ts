/** 75 -> "1:15", 3700 -> "1:01:40". */
export function formatTime(seconds: number): string {
  const total = Math.max(0, Math.floor(seconds));
  const pad = (n: number) => String(n).padStart(2, '0');
  const h = Math.floor(total / 3600);
  const m = Math.floor((total % 3600) / 60);
  const s = total % 60;
  return h > 0 ? `${h}:${pad(m)}:${pad(s)}` : `${m}:${pad(s)}`;
}

export interface PositionSample {
  /** Position when the sample was taken. */
  position: number;
  /** When it was taken, in the clock of the PC (milliseconds). */
  at: number;
  duration: number;
  playing: boolean;
}

/** Where the track must be now, given the last thing the PC said. */
export function currentPosition(sample: PositionSample, pcNow: number): number {
  const elapsed = sample.playing ? (pcNow - sample.at) / 1000 : 0;
  return Math.min(Math.max(0, sample.position + elapsed), sample.duration);
}
