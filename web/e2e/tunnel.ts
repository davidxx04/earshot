import type { Page } from '@playwright/test';

/**
 * The phone talks to the PC over WebRTC data channels, which Playwright cannot route. These helpers change what the app sees
 * inside the page, at the edge of the browser API, as routing used to do. Messages are fragments of one byte of flags (1: final,
 * 2: text) and the data (see src/lib/tunnel/frames.ts); the state is always one text fragment.
 */

/** Every state the PC sends arrives with these changes. */
export async function changeState(page: Page, changes: object): Promise<void> {
  await page.addInitScript((changes) => {
    const property = Object.getOwnPropertyDescriptor(RTCDataChannel.prototype, 'onmessage')!;
    Object.defineProperty(RTCDataChannel.prototype, 'onmessage', {
      get() {
        return property.get!.call(this);
      },
      set(handler: ((event: MessageEvent) => void) | null) {
        if (!handler || !(this as RTCDataChannel).label.startsWith('ws /api/ws')) {
          property.set!.call(this, handler);
          return;
        }
        property.set!.call(this, (event: MessageEvent<ArrayBuffer>) => {
          const bytes = new Uint8Array(event.data);
          if (bytes[0] === 3) {
            try {
              const message = JSON.parse(new TextDecoder().decode(bytes.subarray(1))) as { type: string };
              if (message.type === 'state') {
                const data = new TextEncoder().encode(JSON.stringify({ ...message, ...changes }));
                const frame = new Uint8Array(data.length + 1);
                frame[0] = 3;
                frame.set(data, 1);
                handler.call(this, new MessageEvent('message', { data: frame.buffer }));
                return;
              }
            } catch {
              // Not JSON: the first message, with the status.
            }
          }
          handler.call(this, event);
        });
      },
    });
  }, changes);
}

/** The connection looks like it goes through a relay, or like nothing is known about it. */
export async function linkKind(page: Page, kind: 'relay' | 'unknown'): Promise<void> {
  await page.addInitScript((kind) => {
    const getStats = RTCPeerConnection.prototype.getStats;
    RTCPeerConnection.prototype.getStats = async function (this: RTCPeerConnection, ...args: [MediaStreamTrack?]) {
      const stats = await getStats.apply(this, args);
      if (kind === 'unknown') {
        return new Map() as unknown as RTCStatsReport;
      }
      const copy = new Map<string, unknown>();
      stats.forEach((report: { type: string }, id: string) => {
        copy.set(id, report.type === 'local-candidate' || report.type === 'remote-candidate' ? { ...report, candidateType: 'relay' } : report);
      });
      return copy as unknown as RTCStatsReport;
    };
  }, kind);
}
