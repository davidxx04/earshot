import { describe, expect, it } from 'vitest';
import { adminDictionary } from '../src/admin/texts';
import { dominantColor, makePalette, toHsl } from '../src/lib/color';
import { invertHex, logoFor } from '../src/lib/logo';
import { dictionary, t } from '../src/lib/i18n';
import { currentPosition, formatTime } from '../src/lib/time';

function pixels(...colors: [number, number, number][]): Uint8ClampedArray {
  return new Uint8ClampedArray(colors.flatMap(([r, g, b]) => [r, g, b, 255]));
}

describe('formatTime', () => {
  it.each([
    [0, '0:00'],
    [9.9, '0:09'],
    [75, '1:15'],
    [3700, '1:01:40'],
    [-3, '0:00'],
  ])('%s -> %s', (seconds, text) => expect(formatTime(seconds)).toBe(text));
});

describe('currentPosition', () => {
  const sample = { position: 30, at: 1000, duration: 60 };

  it('advances only while playing', () => {
    expect(currentPosition({ ...sample, playing: true }, 6000)).toBe(35);
    expect(currentPosition({ ...sample, playing: false }, 6000)).toBe(30);
  });

  it('never leaves the track', () => {
    expect(currentPosition({ ...sample, playing: true }, 999_000)).toBe(60);
    expect(currentPosition({ ...sample, position: 1, playing: true }, -9000)).toBe(0);
  });
});

describe('dominantColor', () => {
  it('prefers the vivid color over a larger dull one', () => {
    const color = dominantColor(pixels([60, 58, 57], [62, 60, 59], [61, 59, 58], [220, 60, 30]))!;
    expect(toHsl(color).h).toBeLessThan(20);
    expect(toHsl(color).s).toBeGreaterThan(0.5);
  });

  it('finds nothing in a gray image', () => {
    expect(dominantColor(pixels([0, 0, 0], [128, 128, 128], [255, 255, 255]))).toBeNull();
  });
});

describe('makePalette', () => {
  const lightness = (color: string) => Number(/([\d.]+)%\)$/.exec(color)![1]);

  it('keeps the contrast whatever the cover', () => {
    for (const color of [null, { r: 255, g: 255, b: 0 }, { r: 10, g: 0, b: 60 }, { r: 200, g: 30, b: 30 }]) {
      const palette = makePalette(color);
      expect(lightness(palette.background)).toBeLessThan(10);
      expect(lightness(palette.accent)).toBeGreaterThan(70);
      expect(lightness(palette.onAccent)).toBeLessThan(15);
    }
  });
});

describe('texts', () => {
  it.each<[string, Record<string, string>]>([
    ['phone', dictionary],
    ['admin', adminDictionary],
  ])('every text is written (%s)', (_, texts) => {
    for (const [key, text] of Object.entries(texts)) {
      expect(text.trim(), key).not.toBe('');
    }
  });

  it('fills the gaps', () => {
    expect(t('perHour', 85)).toContain('85');
  });
});

describe('logo', () => {
  const icon =
    '<svg><defs><linearGradient id="a"><stop stop-color="#121212" /><stop stop-color="#000" /></linearGradient></defs>' +
    '<rect width="512" height="512" rx="116" fill="#fff" /><g transform="scale(.34)"><path fill="url(#a)" d="M0 0" /></g></svg>';

  it('turns grays around', () => {
    expect(invertHex('121212')).toBe('#ededed');
    expect(invertHex('000')).toBe('#ffffff');
    expect(invertHex('fff')).toBe('#000000');
  });

  it('leaves the tile out and draws the swooshes larger', () => {
    const svg = logoFor(icon, 'light');
    expect(svg).not.toContain('<rect');
    expect(svg).toContain('scale(.45)');
    expect(svg).toContain('stop-color="#121212"');
  });

  it('is light metal on a dark screen, with gradients of its own', () => {
    const svg = logoFor(icon, 'dark');
    expect(svg).toContain('stop-color="#ededed"');
    expect(svg).toContain('stop-color="#ffffff"');
    expect(svg).toContain('id="logo-dark-a"');
    expect(svg).toContain('url(#logo-dark-a)');
    expect(svg).not.toContain('url(#a)');
  });
});
