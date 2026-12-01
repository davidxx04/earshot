/**
 * The same protocol as the host (Earshot.Core/Tunnel): every message of a data channel travels in fragments of one byte of
 * flags and at most 60 KB of data, and the requests of the "rpc" channel are a JSON header and a body.
 */
export const MAX_FRAGMENT_DATA = 60 * 1024;
const FINAL = 1;
const TEXT = 2;

export function split(data: Uint8Array<ArrayBuffer>, text: boolean): Uint8Array<ArrayBuffer>[] {
  const fragments: Uint8Array<ArrayBuffer>[] = [];
  let offset = 0;
  do {
    const length = Math.min(MAX_FRAGMENT_DATA, data.length - offset);
    const last = offset + length === data.length;
    const fragment = new Uint8Array(length + 1);
    fragment[0] = (last ? FINAL : 0) | (text ? TEXT : 0);
    fragment.set(data.subarray(offset, offset + length), 1);
    fragments.push(fragment);
    offset += length;
  } while (offset < data.length);
  return fragments;
}

export interface Message {
  data: Uint8Array<ArrayBuffer>;
  text: boolean;
}

/** Puts the fragments of one channel back together. */
export class Reassembler {
  private parts: Uint8Array<ArrayBuffer>[] = [];
  private size = 0;

  constructor(private readonly maxBytes: number) {}

  /** The whole message when this fragment completes one, otherwise null. Throws on an empty fragment or a message too big. */
  add(fragment: Uint8Array<ArrayBuffer>): Message | null {
    if (fragment.length === 0) {
      throw new Error('Empty fragment');
    }
    if (this.size + fragment.length - 1 > this.maxBytes) {
      this.parts = [];
      this.size = 0;
      throw new Error('Message too big');
    }
    const flags = fragment[0]!;
    this.parts.push(fragment.subarray(1));
    this.size += fragment.length - 1;
    if ((flags & FINAL) === 0) {
      return null;
    }
    const data = this.parts.length === 1 ? this.parts[0]! : concat(this.parts, this.size);
    this.parts = [];
    this.size = 0;
    return { data, text: (flags & TEXT) !== 0 };
  }
}

export function encodeEnvelope(header: object, body: Uint8Array<ArrayBuffer> = new Uint8Array()): Uint8Array<ArrayBuffer> {
  const json = new TextEncoder().encode(JSON.stringify(header));
  const message = new Uint8Array(4 + json.length + body.length);
  new DataView(message.buffer).setUint32(0, json.length);
  message.set(json, 4);
  message.set(body, 4 + json.length);
  return message;
}

export function decodeEnvelope<T>(message: Uint8Array<ArrayBuffer>): { header: T; body: Uint8Array<ArrayBuffer> } {
  if (message.length < 4) {
    throw new Error('Message too short');
  }
  const length = new DataView(message.buffer, message.byteOffset, message.byteLength).getUint32(0);
  if (length > message.length - 4) {
    throw new Error('Bad header length');
  }
  const header = JSON.parse(new TextDecoder().decode(message.subarray(4, 4 + length))) as T;
  return { header, body: message.slice(4 + length) };
}

function concat(parts: Uint8Array<ArrayBuffer>[], size: number): Uint8Array<ArrayBuffer> {
  const whole = new Uint8Array(size);
  let offset = 0;
  for (const part of parts) {
    whole.set(part, offset);
    offset += part.length;
  }
  return whole;
}

export function toBase64Url(bytes: Uint8Array<ArrayBuffer>): string {
  let binary = '';
  for (const byte of bytes) {
    binary += String.fromCharCode(byte);
  }
  return btoa(binary).replaceAll('+', '-').replaceAll('/', '_').replace(/=+$/, '');
}

export function fromBase64Url(text: string): Uint8Array<ArrayBuffer> {
  const base64 = text.replaceAll('-', '+').replaceAll('_', '/');
  const binary = atob(base64 + '='.repeat((4 - (base64.length % 4)) % 4));
  return Uint8Array.from(binary, (c) => c.charCodeAt(0));
}
