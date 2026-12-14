export interface Rgb {
  r: number;
  g: number;
  b: number;
}

export interface Palette {
  /** Dark tone for the background. */
  background: string;
  /** Same hue, a bit lighter, for the top of the gradient. */
  glow: string;
  /** Light tone for the buttons, readable over the background. */
  accent: string;
  /** Color of the text over the accent. */
  onAccent: string;
  /** What is on (a like, shuffle, the keyboard): the accent, or a light blue when the buttons are almost white. */
  highlight: string;
}

/**
 * Without a cover, or with a gray one, the colors of the logo: near black, a white that is a little gray and a little blue
 * for the buttons, and a light blue for what is on.
 */
const NEUTRAL: Palette = {
  background: 'hsl(220 9% 5.5%)',
  glow: 'hsl(220 8% 13%)',
  accent: 'hsl(214 24% 91%)',
  onAccent: 'hsl(220 14% 8%)',
  highlight: 'hsl(214 92% 80%)',
};

/**
 * Finds the color that stands out in an image: the hue with the most weight, where vivid pixels
 * weigh more than dull ones. `pixels` is RGBA, as it comes from a canvas.
 */
export function dominantColor(pixels: Uint8ClampedArray): Rgb | null {
  const BUCKETS = 24;
  const buckets = Array.from({ length: BUCKETS }, () => ({ weight: 0, r: 0, g: 0, b: 0 }));
  for (let i = 0; i + 3 < pixels.length; i += 4) {
    const r = pixels[i]!;
    const g = pixels[i + 1]!;
    const b = pixels[i + 2]!;
    const { h, s, l } = toHsl({ r, g, b });
    if (pixels[i + 3]! < 128 || l < 0.08 || l > 0.95) {
      continue;
    }
    const weight = s * s * (1 - Math.abs(l - 0.5));
    const bucket = buckets[Math.min(BUCKETS - 1, Math.floor((h / 360) * BUCKETS))]!;
    bucket.weight += weight;
    bucket.r += r * weight;
    bucket.g += g * weight;
    bucket.b += b * weight;
  }
  const best = buckets.reduce((a, b) => (b.weight > a.weight ? b : a));
  if (best.weight < (pixels.length / 4) * 0.002) {
    return null;
  }
  return { r: best.r / best.weight, g: best.g / best.weight, b: best.b / best.weight };
}

/** Builds the colors of the screen from the color of the cover. */
export function makePalette(color: Rgb | null): Palette {
  if (!color) {
    return NEUTRAL;
  }
  const { h, s } = toHsl(color);
  const saturation = Math.min(s, 0.75);
  const accent = hsl(h, Math.max(0.45, saturation), 0.76);
  return {
    background: hsl(h, saturation * 0.35, 0.065),
    glow: hsl(h, saturation * 0.62, 0.16),
    accent,
    onAccent: hsl(h, 0.5, 0.1),
    highlight: accent,
  };
}

export function toHsl({ r, g, b }: Rgb): { h: number; s: number; l: number } {
  const [rn, gn, bn] = [r / 255, g / 255, b / 255];
  const max = Math.max(rn, gn, bn);
  const min = Math.min(rn, gn, bn);
  const l = (max + min) / 2;
  const d = max - min;
  if (d === 0) {
    return { h: 0, s: 0, l };
  }
  const s = d / (1 - Math.abs(2 * l - 1));
  let h: number;
  if (max === rn) {
    h = ((gn - bn) / d + 6) % 6;
  } else if (max === gn) {
    h = (bn - rn) / d + 2;
  } else {
    h = (rn - gn) / d + 4;
  }
  return { h: h * 60, s, l };
}

function hsl(h: number, s: number, l: number): string {
  return `hsl(${Math.round(h)} ${Math.round(s * 100)}% ${Math.round(l * 1000) / 10}%)`;
}
