/** What the logo sits on: a light page or a dark screen. */
export type Ground = 'light' | 'dark';

/** Turns a gray around (#121212 -> #ededed), so dark metal becomes light metal with the same shine. */
export function invertHex(hex: string): string {
  const full = hex.length === 3 ? [...hex].map((digit) => digit + digit).join('') : hex;
  const value = 0xffffff - parseInt(full, 16);
  return `#${value.toString(16).padStart(6, '0')}`;
}

/**
 * The logo for a page, from the drawing of the app icon: the swooshes without their white tile, drawn larger.
 * On a dark screen every gray is turned around, so the metal still reads. The gradients get names of their own,
 * so a light and a dark logo on one page do not borrow each other's colors.
 */
export function logoFor(icon: string, ground: Ground): string {
  const prefix = `logo-${ground}-`;
  const svg = icon
    .replace(/<rect[^>]*>/, '')
    .replace('scale(.34)', 'scale(.45)')
    .replace(/id="([a-z])"/g, `id="${prefix}$1"`)
    .replace(/url\(#([a-z])\)/g, `url(#${prefix}$1)`);
  return ground === 'light' ? svg : svg.replace(/stop-color="#([0-9a-f]{3}|[0-9a-f]{6})"/gi, (_, hex: string) => `stop-color="${invertHex(hex)}"`);
}
