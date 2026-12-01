/**
 * Turns touches into what the remote view understands. Pure logic: it receives pointer events with their time and returns
 * events, so it can be tested without a browser.
 *
 * Two fingers move the view (pinch and pan). One finger uses the window:
 * tap = click, double tap = double click, long press = right click, drag = scroll.
 *
 * A tap is a click as soon as the finger is lifted, without waiting to see if a second one comes. A second tap close in time
 * and place clicks again on the same point as the first, which Windows takes as a double click, like with a mouse.
 */

/** Longest time between the two taps of a double tap. */
export const DOUBLE_TAP_MS = 300;
export const LONG_PRESS_MS = 500;

/** Pixels a finger can move and still be a tap. */
export const MOVE_TOLERANCE = 12;

/** Pixels between the two taps of a double tap. */
export const DOUBLE_TAP_DISTANCE = 40;

export interface Point {
  x: number;
  y: number;
}

export type GestureEvent =
  | { type: 'tap'; at: Point }
  | { type: 'longPress'; at: Point }
  | { type: 'scroll'; at: Point; dx: number; dy: number }
  | { type: 'pinch'; center: Point; scale: number; dx: number; dy: number };

interface Finger extends Point {
  startX: number;
  startY: number;
}

type Mode = 'idle' | 'pressing' | 'scrolling' | 'view' | 'done';

export class GestureRecognizer {
  private fingers = new Map<number, Finger>();
  private mode: Mode = 'idle';
  private pressedAt = 0;
  private lastTap: { at: Point; time: number } | null = null;

  down(id: number, x: number, y: number, time: number): GestureEvent[] {
    const events = this.tick(time);
    this.fingers.set(id, { x, y, startX: x, startY: y });
    if (this.fingers.size === 1) {
      this.mode = 'pressing';
      this.pressedAt = time;
    } else if (this.fingers.size === 2) {
      // A second finger means the view, even if the first one had started to scroll.
      this.mode = 'view';
    }
    return events;
  }

  move(id: number, x: number, y: number, time: number): GestureEvent[] {
    const events = this.tick(time);
    const finger = this.fingers.get(id);
    if (!finger) {
      return events;
    }
    if (this.mode === 'view' && this.fingers.size >= 2) {
      const before = this.pair();
      finger.x = x;
      finger.y = y;
      const after = this.pair();
      events.push({
        type: 'pinch',
        center: after.center,
        scale: before.distance > 0 ? after.distance / before.distance : 1,
        dx: after.center.x - before.center.x,
        dy: after.center.y - before.center.y,
      });
      return events;
    }
    if (this.mode === 'pressing' && Math.hypot(x - finger.startX, y - finger.startY) > MOVE_TOLERANCE) {
      this.mode = 'scrolling';
    }
    if (this.mode === 'scrolling') {
      events.push({ type: 'scroll', at: { x: finger.startX, y: finger.startY }, dx: x - finger.x, dy: y - finger.y });
    }
    finger.x = x;
    finger.y = y;
    return events;
  }

  up(id: number, time: number): GestureEvent[] {
    const events = this.tick(time);
    const finger = this.fingers.get(id);
    if (!finger) {
      return events;
    }
    this.fingers.delete(id);
    if (this.mode === 'pressing') {
      events.push(...this.finishTap({ x: finger.startX, y: finger.startY }, time));
    }
    if (this.fingers.size === 0) {
      this.mode = 'idle';
    } else {
      // Until every finger is up, what is left of a two-finger gesture does nothing.
      this.mode = 'done';
    }
    return events;
  }

  cancel(): void {
    this.fingers.clear();
    this.mode = 'idle';
    this.lastTap = null;
  }

  /** Call it at least every few tens of milliseconds while there is activity, so time-based gestures fire. */
  tick(time: number): GestureEvent[] {
    const events: GestureEvent[] = [];
    if (this.mode === 'pressing' && time - this.pressedAt >= LONG_PRESS_MS) {
      const finger = [...this.fingers.values()][0]!;
      events.push({ type: 'longPress', at: { x: finger.startX, y: finger.startY } });
      this.mode = 'done';
    }
    return events;
  }

  /** True if something is waiting for time to pass. */
  get isWaiting(): boolean {
    return this.mode === 'pressing';
  }

  private finishTap(at: Point, time: number): GestureEvent[] {
    const first = this.lastTap;
    if (first && time - first.time <= DOUBLE_TAP_MS && Math.hypot(at.x - first.at.x, at.y - first.at.y) <= DOUBLE_TAP_DISTANCE) {
      // The second half of a double tap. A third tap starts again.
      this.lastTap = null;
      return [{ type: 'tap', at: first.at }];
    }
    this.lastTap = { at, time };
    return [{ type: 'tap', at }];
  }

  private pair(): { center: Point; distance: number } {
    const [a, b] = [...this.fingers.values()] as [Finger, Finger];
    return { center: { x: (a.x + b.x) / 2, y: (a.y + b.y) / 2 }, distance: Math.hypot(a.x - b.x, a.y - b.y) };
  }
}
