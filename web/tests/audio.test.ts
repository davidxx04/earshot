import { describe, expect, it } from 'vitest';
import { Backoff } from '../src/lib/backoff';
import { DelayTarget, jumpToLive, StallDetector, towardsLive } from '../src/lib/liveBuffer';
import { isMetered, isQualitySetting, QUALITIES, resolveQuality, resolveVideoQuality } from '../src/lib/quality';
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
    expect(jumpToLive(10, 11, 1)).toBeNull();
    expect(jumpToLive(10, 14, 1)).toBeNull();
  });

  it('jumps to the target when it is more than 3 seconds over it', () => {
    expect(jumpToLive(10, 14.5, 1)).toBe(13.5);
    expect(jumpToLive(0, 60, 1.5)).toBe(58.5);
  });
});

describe('towardsLive', () => {
  it('goes to the target from live, so playing again or a command has the least delay', () => {
    expect(towardsLive(10, 14, 1)).toBe(13);
  });

  it('does not move for little, nor backwards', () => {
    expect(towardsLive(10, 11.2, 1)).toBeNull();
    expect(towardsLive(10, 10.5, 1)).toBeNull();
  });
});

describe('DelayTarget', () => {
  it('starts small, and each stall raises it up to the safe value', () => {
    const delay = new DelayTarget(0.5, 1);
    expect(delay.value).toBe(0.5);
    delay.onStall();
    expect(delay.value).toBe(0.75);
    delay.onStall();
    delay.onStall();
    expect(delay.value).toBe(1);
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

  it('says how long it has been quiet, and without a connection, forever', () => {
    const watch = new SilenceWatch(6000);
    expect(watch.quietFor(100)).toBe(Infinity);
    watch.heard(1000);
    expect(watch.quietFor(2500)).toBe(1500);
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

  it('Opus starts with half a second and FLAC with 0.8, and a network that stalls gets up to one and one and a half', () => {
    expect([QUALITIES.high.fastTarget, QUALITIES.high.target]).toEqual([0.5, 1]);
    expect([QUALITIES.saver.fastTarget, QUALITIES.saver.target]).toEqual([0.5, 1]);
    expect([QUALITIES.max.fastTarget, QUALITIES.max.target]).toEqual([0.8, 1.5]);
  });

  it('the picture is High on wifi and Saver on mobile data, and Maximum only when chosen', () => {
    expect(resolveVideoQuality('auto', false)).toBe('high');
    expect(resolveVideoQuality('auto', true)).toBe('saver');
    expect(resolveVideoQuality('max', true)).toBe('max');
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
