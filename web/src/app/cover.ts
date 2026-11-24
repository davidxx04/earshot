import { dominantColor, makePalette, type Palette } from '../lib/color';

export interface Cover {
  key: string;
  /** Local copy of the image, also used by the lock screen. */
  url: string;
  type: string;
  palette: Palette;
}

const SAMPLE_SIZE = 48;

/** Downloads a cover from the PC and finds its colors. Null if it is not available. */
export async function loadCover(key: string): Promise<Cover | null> {
  try {
    const response = await fetch(`/api/cover/${key}`);
    if (!response.ok) {
      return null;
    }
    const blob = await response.blob();
    return { key, url: URL.createObjectURL(blob), type: blob.type, palette: await paletteOf(blob) };
  } catch {
    return null;
  }
}

async function paletteOf(image: Blob): Promise<Palette> {
  try {
    const bitmap = await createImageBitmap(image, { resizeWidth: SAMPLE_SIZE, resizeHeight: SAMPLE_SIZE });
    const context = new OffscreenCanvas(SAMPLE_SIZE, SAMPLE_SIZE).getContext('2d')!;
    context.drawImage(bitmap, 0, 0);
    bitmap.close();
    return makePalette(dominantColor(context.getImageData(0, 0, SAMPLE_SIZE, SAMPLE_SIZE).data));
  } catch {
    return makePalette(null);
  }
}
