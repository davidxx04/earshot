import { describe, expect, it } from 'vitest';
import { DOUBLE_TAP_MS, GestureRecognizer, LONG_PRESS_MS, type GestureEvent } from '../src/lib/gestures';
import { diffText, FILLER } from '../src/lib/textDiff';
import { MAX_ZOOM, Viewport } from '../src/lib/viewport';

const types = (events: GestureEvent[]) => events.map((e) => e.type);

describe('one finger', () => {
  it('a tap waits in case a second one comes', () => {
    const g = new GestureRecognizer();
    expect(g.down(1, 100, 50, 0)).toEqual([]);
    expect(g.up(1, 80)).toEqual([]);
    expect(g.isWaiting).toBe(true);
    expect(g.tick(80 + DOUBLE_TAP_MS - 1)).toEqual([]);
    expect(g.tick(80 + DOUBLE_TAP_MS)).toEqual([{ type: 'tap', at: { x: 100, y: 50 } }]);
    expect(g.isWaiting).toBe(false);
  });

  it('two taps are a double tap, and not a tap as well', () => {
    const g = new GestureRecognizer();
    g.down(1, 100, 50, 0);
    g.up(1, 60);
    g.down(1, 104, 53, 180);
    expect(g.up(1, 240)).toEqual([{ type: 'doubleTap', at: { x: 100, y: 50 } }]);
    expect(g.tick(2000)).toEqual([]);
  });

  it('two slow taps are two taps', () => {
    const g = new GestureRecognizer();
    g.down(1, 100, 50, 0);
    g.up(1, 60);
    expect(types(g.down(1, 100, 50, 400))).toEqual(['tap']);
    g.up(1, 460);
    expect(types(g.tick(1000))).toEqual(['tap']);
  });

  it('two quick taps far from each other are two taps', () => {
    const g = new GestureRecognizer();
    g.down(1, 100, 50, 0);
    g.up(1, 50);
    g.down(1, 300, 50, 100);
    expect(g.up(1, 150)).toEqual([{ type: 'tap', at: { x: 100, y: 50 } }]);
    expect(g.tick(600)).toEqual([{ type: 'tap', at: { x: 300, y: 50 } }]);
  });

  it('three taps are a double tap and a tap', () => {
    const g = new GestureRecognizer();
    const events: GestureEvent[] = [];
    for (const time of [0, 120, 240]) {
      events.push(...g.down(1, 100, 50, time), ...g.up(1, time + 40));
    }
    events.push(...g.tick(1000));
    expect(types(events)).toEqual(['doubleTap', 'tap']);
  });

  it('holding is a long press, only once, and lifting adds nothing', () => {
    const g = new GestureRecognizer();
    g.down(1, 10, 20, 0);
    expect(g.tick(LONG_PRESS_MS - 1)).toEqual([]);
    expect(g.tick(LONG_PRESS_MS)).toEqual([{ type: 'longPress', at: { x: 10, y: 20 } }]);
    expect(g.tick(LONG_PRESS_MS + 500)).toEqual([]);
    expect(g.up(1, LONG_PRESS_MS + 600)).toEqual([]);
    expect(g.tick(5000)).toEqual([]);
  });

  it('a trembling finger is still a tap', () => {
    const g = new GestureRecognizer();
    g.down(1, 100, 100, 0);
    expect(g.move(1, 105, 103, 30)).toEqual([]);
    g.up(1, 60);
    expect(g.tick(400)).toEqual([{ type: 'tap', at: { x: 100, y: 100 } }]);
  });

  it('dragging scrolls from where it started, and is not a tap', () => {
    const g = new GestureRecognizer();
    g.down(1, 100, 100, 0);
    const first = g.move(1, 100, 130, 20);
    const second = g.move(1, 95, 150, 40);
    expect(first).toEqual([{ type: 'scroll', at: { x: 100, y: 100 }, dx: 0, dy: 30 }]);
    expect(second).toEqual([{ type: 'scroll', at: { x: 100, y: 100 }, dx: -5, dy: 20 }]);
    expect(g.up(1, 60)).toEqual([]);
    expect(g.tick(1000)).toEqual([]);
  });

  it('moving slowly for long is scrolling, not a long press', () => {
    const g = new GestureRecognizer();
    g.down(1, 100, 100, 0);
    g.move(1, 100, 140, 300);
    expect(types(g.tick(900))).toEqual([]);
  });

  it('a tap followed by a drag is both things', () => {
    const g = new GestureRecognizer();
    g.down(1, 100, 100, 0);
    g.up(1, 50);
    g.down(1, 100, 100, 150);
    expect(types(g.move(1, 100, 140, 180))).toEqual(['tap', 'scroll']);
  });

  it('a cancelled touch does nothing', () => {
    const g = new GestureRecognizer();
    g.down(1, 100, 100, 0);
    g.cancel();
    expect(g.tick(1000)).toEqual([]);
    expect(g.up(1, 1100)).toEqual([]);
  });
});

describe('two fingers', () => {
  it('pinch', () => {
    const g = new GestureRecognizer();
    g.down(1, 100, 100, 0);
    g.down(2, 200, 100, 10);
    expect(g.move(2, 300, 100, 20)).toEqual([{ type: 'pinch', center: { x: 200, y: 100 }, scale: 2, dx: 50, dy: 0 }]);
  });

  it('move the view without zoom', () => {
    const g = new GestureRecognizer();
    g.down(1, 100, 100, 0);
    g.down(2, 200, 100, 10);
    const events = [...g.move(1, 110, 120, 20), ...g.move(2, 210, 120, 20)] as Extract<GestureEvent, { type: 'pinch' }>[];
    expect(events.reduce((sum, e) => sum + e.dx, 0)).toBeCloseTo(10);
    expect(events.reduce((sum, e) => sum + e.dy, 0)).toBeCloseTo(20);
    expect(events.reduce((product, e) => product * e.scale, 1)).toBeCloseTo(1);
  });

  it('never touch the window: no taps, presses or scroll, not even when lifting one', () => {
    const g = new GestureRecognizer();
    const events = [
      ...g.down(1, 100, 100, 0),
      ...g.down(2, 200, 100, 10),
      ...g.tick(900),
      ...g.up(2, 950),
      ...g.move(1, 100, 300, 1000),
      ...g.up(1, 1100),
      ...g.tick(3000),
    ];
    expect(events).toEqual([]);
  });

  it('a second finger stops a scroll', () => {
    const g = new GestureRecognizer();
    g.down(1, 100, 100, 0);
    expect(types(g.move(1, 100, 150, 20))).toEqual(['scroll']);
    g.down(2, 200, 150, 30);
    expect(types(g.move(1, 100, 200, 40))).toEqual(['pinch']);
  });

  it('after everything is lifted, one finger works again', () => {
    const g = new GestureRecognizer();
    g.down(1, 0, 0, 0);
    g.down(2, 50, 0, 10);
    g.up(1, 20);
    g.up(2, 30);
    g.down(3, 70, 70, 100);
    g.up(3, 130);
    expect(g.tick(1000)).toEqual([{ type: 'tap', at: { x: 70, y: 70 } }]);
  });
});

describe('Viewport', () => {
  const viewport = () => {
    const v = new Viewport();
    v.setScreen({ width: 400, height: 800 });
    v.setPicture({ width: 1600, height: 1200 });
    return v;
  };

  it('fits the window in the screen', () => {
    expect(viewport().rect).toEqual({ x: 0, y: 250, width: 400, height: 300 });
  });

  it('maps the touched point to the window', () => {
    expect(viewport().toNormalized({ x: 200, y: 400 })).toEqual({ x: 0.5, y: 0.5 });
    expect(viewport().toNormalized({ x: 0, y: 250 })).toEqual({ x: 0, y: 0 });
  });

  it('ignores the black bars', () => {
    expect(viewport().toNormalized({ x: 200, y: 100 })).toBeNull();
    expect(viewport().toNormalized({ x: 200, y: 551 })).toBeNull();
  });

  it('what is under the fingers stays under them', () => {
    const v = viewport();
    const at = { x: 130, y: 380 };
    const before = v.toNormalized(at)!;
    v.pinch(at, 1.8, 0, 0);
    v.pinch(at, 1.5, 0, 0);
    const after = v.toNormalized(at)!;
    expect(after.x).toBeCloseTo(before.x);
    // Vertically it stays centered until it is taller than the screen.
    expect(v.zoom).toBeCloseTo(2.7);
  });

  it('keeps the zoom between 1 and 5', () => {
    const v = viewport();
    v.pinch({ x: 200, y: 400 }, 100, 0, 0);
    expect(v.zoom).toBe(MAX_ZOOM);
    v.pinch({ x: 200, y: 400 }, 0.0001, 0, 0);
    expect(v.zoom).toBe(1);
  });

  it('never leaves the window out of the screen', () => {
    const v = viewport();
    v.pinch({ x: 200, y: 400 }, 4, 0, 0);
    v.pinch({ x: 200, y: 400 }, 1, 99_999, 99_999);
    expect(v.rect.x).toBeCloseTo(0);
    v.pinch({ x: 200, y: 400 }, 1, -99_999, -99_999);
    expect(v.rect.x + v.rect.width).toBeCloseTo(400);
  });

  it('goes back to 1 and to the center', () => {
    const v = viewport();
    v.pinch({ x: 50, y: 300 }, 3, 40, 10);
    v.reset();
    expect(v.rect).toEqual({ x: 0, y: 250, width: 400, height: 300 });
  });

  it('adapts when the phone rotates', () => {
    const v = viewport();
    v.setScreen({ width: 800, height: 400 });
    expect(v.rect.height).toBeCloseTo(400);
    expect(v.toNormalized({ x: 400, y: 200 })).toEqual({ x: 0.5, y: 0.5 });
  });
});

describe('diffText', () => {
  it('typing', () => expect(diffText(`${FILLER}ho`, `${FILLER}hol`)).toEqual({ backspaces: 0, text: 'l' }));
  it('deleting', () => expect(diffText(`${FILLER}hol`, `${FILLER}ho`)).toEqual({ backspaces: 1, text: '' }));
  it('deleting with nothing typed', () => expect(diffText(FILLER, FILLER.slice(1))).toEqual({ backspaces: 1, text: '' }));
  it('the keyboard corrects a word', () => expect(diffText(`${FILLER}teh`, `${FILLER}the `)).toEqual({ backspaces: 2, text: 'he ' }));
  it('accents and emoji count as one character', () => {
    expect(diffText('canción🎵', 'canción')).toEqual({ backspaces: 1, text: '' });
    expect(diffText('', 'ñ🎵')).toEqual({ backspaces: 0, text: 'ñ🎵' });
  });
  it('never sends the filler', () => expect(diffText('', `${FILLER}a`).text).toBe('a'));
});
