import { fromBase64Url, toBase64Url } from './frames';

/** The PC this phone belongs to: its public key, from the QR, and the token that pairing gave. */
export interface HostInfo {
  key: string;
  device?: string;
}

const STORAGE_KEY = 'earshot.host';

export function loadHost(): HostInfo | null {
  try {
    const info = JSON.parse(localStorage.getItem(STORAGE_KEY) ?? 'null') as HostInfo | null;
    return info && typeof info.key === 'string' ? info : null;
  } catch {
    return null;
  }
}

export function saveHost(info: HostInfo | null): void {
  try {
    if (info) {
      localStorage.setItem(STORAGE_KEY, JSON.stringify(info));
    } else {
      localStorage.removeItem(STORAGE_KEY);
    }
  } catch {
    // Private mode: it lasts as long as the page.
  }
}

/** What the QR carries after the #, which browsers never send anywhere: <c>k=key&t=token</c>. */
export function parsePairLink(hash: string): { key: string; token: string } | null {
  const params = new URLSearchParams(hash.replace(/^#/, ''));
  const key = params.get('k');
  const token = params.get('t');
  return key && token && /^[A-Za-z0-9_-]+$/.test(key) ? { key, token } : null;
}

/** The room of the PC in the introduction server: the first 22 characters of the SHA-256 of its key, in base64url. */
export async function roomOf(key: string): Promise<string> {
  const hash = new Uint8Array(await crypto.subtle.digest('SHA-256', fromBase64Url(key)));
  return toBase64Url(hash).slice(0, 22);
}

/** True when the PC signed this text with the key of the QR (ECDSA P-256, SHA-256). */
export async function signedByHost(key: string, text: string, signature: string): Promise<boolean> {
  try {
    const publicKey = await crypto.subtle.importKey('spki', fromBase64Url(key), { name: 'ECDSA', namedCurve: 'P-256' }, false, ['verify']);
    return await crypto.subtle.verify({ name: 'ECDSA', hash: 'SHA-256' }, publicKey, fromBase64Url(signature), new TextEncoder().encode(text));
  } catch {
    return false;
  }
}
