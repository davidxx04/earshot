import { describe, expect, it } from 'vitest';
import { Backoff } from '../src/lib/backoff';
import { jumpToLive, StallDetector } from '../src/lib/liveBuffer';
import { isMetered, isQualitySetting, QUALITIES, resolveQuality } from '../src/lib/quality';
import { SilenceWatch } from '../src/lib/silence';
import { Throughput } from '../src/lib/throughput';

describe('Backoff', () => {
  it('doubles from half a second up to ten', () => {
    const backoff = new Backoff();
    expect(Array.from({ length: 7 }, () => backoff.next())).toEqual([500, 1000, 2000, 4000, 8000, 10_000, 10_000]);
  });

  it('starts over when the connection works', () => {
    const backoff = new Backoff();
    backoff.next();
    backoff.next();
    backoff.reset();
    expect(backoff.next()).toBe(500);
  });
});

describe('jumpToLive', () => {
  it('does nothing while the delay is acceptable', () => {
    expect(jumpToLive(10, 12, 2)).toBeNull();
    expect(jumpToLive(10, 18, 2)).toBeNull();
  });

  it('jumps to the target when it is more than 8 seconds behind', () => {
    expect(jumpToLive(10, 18.5, 2)).toBe(16.5);
    expect(jumpToLive(0, 60, 3)).toBe(57);
  });
});

describe('StallDetector', () => {
  it('fires after five seconds without progress', () => {
    const stall = new StallDetector();
    stall.reset(0);
    expect(stall.check(1, 1000)).toBe(false);
    expect(stall.check(1, 5900)).toBe(false);
    expect(stall.check(1, 6000)).toBe(true);
  });

  it('any progress starts the count again', () => {
    const stall = new StallDetector();
    stall.reset(0);
    stall.check(1, 1000);
    expect(stall.check(1.1, 5900)).toBe(false);
    expect(stall.check(1.1, 10_800)).toBe(false);
    expect(stall.check(1.1, 10_900)).toBe(true);
  });

  it('a new connection gets its own five seconds', () => {
    const stall = new StallDetector();
    stall.reset(0);
    stall.check(1, 1000);
    stall.reset(7000);
    expect(stall.check(1, 7100)).toBe(false);
    expect(stall.check(1, 12_099)).toBe(false);
    expect(stall.check(1, 12_100)).toBe(true);
  });
});

describe('SilenceWatch', () => {
  it('notices a connection that hangs', () => {
    const watch = new SilenceWatch(6000);
    watch.heard(1000);
    expect(watch.isDead(6999)).toBe(false);
    expect(watch.isDead(7000)).toBe(true);
  });

  it('every byte gives it more time', () => {
    const watch = new SilenceWatch(6000);
    watch.heard(0);
    watch.heard(5000);
    expect(watch.isDead(10_999)).toBe(false);
  });

  it('without a connection there is nothing to notice', () => {
    const watch = new SilenceWatch(6000);
    expect(watch.isDead(99_999)).toBe(false);
    watch.heard(0);
    watch.stop();
    expect(watch.isDead(99_999)).toBe(false);
  });
});

describe('quality', () => {
  it('auto is lossless on wifi and Opus 192 on mobile data', () => {
    expect(resolveQuality('auto', false)).toBe('max');
    expect(resolveQuality('auto', true)).toBe('high');
  });

  it('a fixed choice ignores the network', () => {
    expect(resolveQuality('max', true)).toBe('max');
    expect(resolveQuality('saver', false)).toBe('saver');
  });

  it('unknown networks count as wifi, and saving data counts as mobile', () => {
    expect(isMetered(undefined)).toBe(false);
    expect(isMetered('wifi')).toBe(false);
    expect(isMetered('cellular')).toBe(true);
    expect(isMetered('wifi', true)).toBe(true);
  });

  it('rejects settings that do not exist', () => {
    expect(isQualitySetting('auto')).toBe(true);
    expect(isQualitySetting('ultra')).toBe(false);
    expect(isQualitySetting(null)).toBe(false);
  });

  it('Opus keeps about two seconds and FLAC about three', () => {
    expect(QUALITIES.high.target).toBe(2);
    expect(QUALITIES.max.target).toBe(3);
  });
});

describe('Throughput', () => {
  it('measures kbps', () => {
    const throughput = new Throughput();
    for (let i = 0; i <= 10; i++) {
      throughput.add(24_000, i * 1000);
    }
    expect(throughput.kbps(10_000)).toBeCloseTo(192, 0);
  });

  it('says nothing until it has seen enough', () => {
    const throughput = new Throughput();
    expect(throughput.kbps(0)).toBeNull();
    throughput.add(1000, 0);
    expect(throughput.kbps(500)).toBeNull();
  });

  it('forgets the past', () => {
    const throughput = new Throughput(5000);
    throughput.add(1_000_000, 0);
    for (let t = 6000; t <= 10_000; t += 1000) {
      throughput.add(1000, t);
    }
    expect(throughput.kbps(10_000)).toBeCloseTo(8, 0);
  });
});
