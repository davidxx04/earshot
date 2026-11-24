/** Draws on a canvas the pictures that arrive from the PC: H.264 with WebCodecs, or JPEG where there is no WebCodecs. */

/** Profile of the streams the PC sends, to ask the browser whether it can decode them. */
const TYPICAL_CODEC = 'avc1.4d4028';

const VIDEO = 1;
const HEADER = 6;

export async function supportsVideo(): Promise<boolean> {
  if (!('VideoDecoder' in globalThis)) {
    return false;
  }
  try {
    return (await VideoDecoder.isConfigSupported({ codec: TYPICAL_CODEC, optimizeForLatency: true })).supported ?? false;
  } catch {
    return false;
  }
}

export interface Packet {
  kind: number;
  isKey: boolean;
  seq: number;
  data: Uint8Array<ArrayBuffer>;
}

/** 1 byte of kind, 1 of flags, 4 with the number of the picture, and the picture. */
export function readPacket(buffer: ArrayBuffer): Packet {
  const view = new DataView(buffer);
  return {
    kind: view.getUint8(0),
    isKey: (view.getUint8(1) & 1) === 1,
    seq: view.getUint32(2, true),
    data: new Uint8Array(buffer, HEADER),
  };
}

export class Screen {
  private decoder: VideoDecoder | null = null;
  private codec = '';
  private needsKey = true;
  private frames = 0;
  private readonly context: CanvasRenderingContext2D;

  constructor(
    private readonly canvas: HTMLCanvasElement,
    /** The decoder has lost track and needs to start from a key picture. */
    private readonly onNeedsKey: () => void,
  ) {
    this.context = canvas.getContext('2d', { alpha: false, desynchronized: true })!;
  }

  configure(codec: string, width: number, height: number): void {
    this.codec = codec;
    this.needsKey = true;
    if (this.canvas.width !== width || this.canvas.height !== height) {
      this.canvas.width = width;
      this.canvas.height = height;
    }
    if (codec !== 'jpeg') {
      this.openDecoder();
    }
  }

  show(packet: Packet): void {
    if (packet.kind !== VIDEO) {
      void this.showJpeg(packet.data);
      return;
    }
    if (!this.decoder || this.decoder.state !== 'configured' || (this.needsKey && !packet.isKey)) {
      return;
    }
    this.needsKey = false;
    // No description in the configuration: the data is Annex B.
    this.decoder.decode(new EncodedVideoChunk({ type: packet.isKey ? 'key' : 'delta', timestamp: packet.seq * 33_333, data: packet.data }));
  }

  close(): void {
    this.closeDecoder();
  }

  private openDecoder(): void {
    this.closeDecoder();
    const decoder = new VideoDecoder({
      output: (frame) => {
        this.context.drawImage(frame, 0, 0, this.canvas.width, this.canvas.height);
        frame.close();
        this.count();
      },
      error: () => {
        if (this.decoder === decoder) {
          this.needsKey = true;
          this.openDecoder();
          this.onNeedsKey();
        }
      },
    });
    decoder.configure({ codec: this.codec, optimizeForLatency: true });
    this.decoder = decoder;
  }

  private closeDecoder(): void {
    if (this.decoder && this.decoder.state !== 'closed') {
      this.decoder.close();
    }
    this.decoder = null;
  }

  private async showJpeg(data: Uint8Array<ArrayBuffer>): Promise<void> {
    const bitmap = await createImageBitmap(new Blob([data], { type: 'image/jpeg' }));
    this.context.drawImage(bitmap, 0, 0, this.canvas.width, this.canvas.height);
    bitmap.close();
    this.count();
  }

  /** Visible from the tests. */
  private count(): void {
    this.canvas.dataset.frames = String(++this.frames);
  }
}
