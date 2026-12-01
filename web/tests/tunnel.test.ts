import { describe, expect, it } from 'vitest';
import { decodeEnvelope, encodeEnvelope, fromBase64Url, MAX_FRAGMENT_DATA, Reassembler, split, toBase64Url } from '../src/lib/tunnel/frames';
import { parsePairLink } from '../src/lib/tunnel/hostInfo';

function bytes(length: number): Uint8Array<ArrayBuffer> {
  return Uint8Array.from({ length }, (_, i) => (i * 7) % 251);
}

describe('fragments', () => {
  for (const [size, count] of [[0, 1], [10, 1], [MAX_FRAGMENT_DATA, 1], [MAX_FRAGMENT_DATA + 1, 2], [3 * MAX_FRAGMENT_DATA + 5, 4]] as const) {
    it(`a message of ${size} bytes goes in ${count} and comes back whole`, () => {
      const data = bytes(size);
      const parts = split(data, false);
      expect(parts).toHaveLength(count);
      const reassembler = new Reassembler(1 << 20);
      parts.slice(0, -1).forEach((part) => expect(reassembler.add(part)).toBeNull());
      const message = reassembler.add(parts.at(-1)!);
      expect(message?.text).toBe(false);
      expect(message?.data).toEqual(data);
    });
  }

  it('says when it is text', () => {
    const message = new Reassembler(100).add(split(new TextEncoder().encode('hola'), true)[0]!);
    expect(message?.text).toBe(true);
    expect(new TextDecoder().decode(message!.data)).toBe('hola');
  });

  it('refuses a message too big and goes on with the next one', () => {
    const reassembler = new Reassembler(100);
    expect(() => reassembler.add(split(bytes(MAX_FRAGMENT_DATA + 1), false)[0]!)).toThrow();
    expect(reassembler.add(split(bytes(5), false)[0]!)?.data).toHaveLength(5);
  });

  it('is the same format as the host: flags first, final and text', () => {
    expect([...split(new TextEncoder().encode('a'), true)[0]!]).toEqual([3, 97]);
    expect(split(bytes(MAX_FRAGMENT_DATA + 1), false).map((part) => part[0])).toEqual([0, 1]);
  });
});

describe('envelopes', () => {
  it('keep header and body apart', () => {
    const { header, body } = decodeEnvelope<{ id: number }>(encodeEnvelope({ id: 1 }, Uint8Array.of(1, 2, 3)));
    expect(header).toEqual({ id: 1 });
    expect([...body]).toEqual([1, 2, 3]);
  });

  it('refuse a broken one', () => {
    expect(() => decodeEnvelope(Uint8Array.of(0, 0))).toThrow();
    expect(() => decodeEnvelope(Uint8Array.of(0, 0, 0, 9, 1))).toThrow();
  });
});

describe('the QR link', () => {
  it('carries the key of the PC and a token', () => {
    expect(parsePairLink('#k=abc_-1&t=tok')).toEqual({ key: 'abc_-1', token: 'tok' });
  });

  it('is refused without both, or with a strange key', () => {
    expect(parsePairLink('#t=tok')).toBeNull();
    expect(parsePairLink('#k=abc')).toBeNull();
    expect(parsePairLink('#k=a%20b&t=x')).toBeNull();
    expect(parsePairLink('#oldtoken')).toBeNull();
  });

  it('base64url goes and comes back', () => {
    for (const data of [[], [251], [251, 255], [251, 255, 191, 0]]) {
      expect([...fromBase64Url(toBase64Url(Uint8Array.from(data)))]).toEqual(data);
    }
  });
});
