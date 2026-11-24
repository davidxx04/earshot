import type { Point } from './gestures';

export const MIN_ZOOM = 1;
export const MAX_ZOOM = 5;

export interface Size {
  width: number;
  height: number;
}

/**
 * Where the picture of the window is drawn on the screen of the phone. At zoom 1 the whole window fits;
 * from there it can be enlarged and moved, without ever leaving the screen empty.
 */
export class Viewport {
  zoom = 1;
  private offsetX = 0;
  private offsetY = 0;
  private screen: Size = { width: 1, height: 1 };
  private picture: Size = { width: 1, height: 1 };

  setScreen(size: Size): void {
    this.screen = size;
    this.clamp();
  }

  setPicture(size: Size): void {
    this.picture = size;
    this.clamp();
  }

  reset(): void {
    this.zoom = 1;
    this.offsetX = 0;
    this.offsetY = 0;
  }

  /** Enlarges around a point, which stays under the fingers, and moves. */
  pinch(center: Point, scale: number, dx: number, dy: number): void {
    const zoom = Math.min(MAX_ZOOM, Math.max(MIN_ZOOM, this.zoom * scale));
    const ratio = zoom / this.zoom;
    const middleX = this.screen.width / 2;
    const middleY = this.screen.height / 2;
    this.offsetX = (this.offsetX + middleX - center.x) * ratio - middleX + center.x + dx;
    this.offsetY = (this.offsetY + middleY - center.y) * ratio - middleY + center.y + dy;
    this.zoom = zoom;
    this.clamp();
  }

  /** Rectangle of the picture on the screen. */
  get rect(): { x: number; y: number; width: number; height: number } {
    const fit = Math.min(this.screen.width / this.picture.width, this.screen.height / this.picture.height);
    const width = this.picture.width * fit * this.zoom;
    const height = this.picture.height * fit * this.zoom;
    return {
      x: (this.screen.width - width) / 2 + this.offsetX,
      y: (this.screen.height - height) / 2 + this.offsetY,
      width,
      height,
    };
  }

  /** Point of the screen as 0–1 coordinates of the window. Null if it is outside of it. */
  toNormalized(point: Point): Point | null {
    const rect = this.rect;
    const x = (point.x - rect.x) / rect.width;
    const y = (point.y - rect.y) / rect.height;
    return x >= 0 && x <= 1 && y >= 0 && y <= 1 ? { x, y } : null;
  }

  private clamp(): void {
    const { width, height } = this.rect;
    const limitX = Math.max(0, (width - this.screen.width) / 2);
    const limitY = Math.max(0, (height - this.screen.height) / 2);
    this.offsetX = Math.min(limitX, Math.max(-limitX, this.offsetX));
    this.offsetY = Math.min(limitY, Math.max(-limitY, this.offsetY));
  }
}
