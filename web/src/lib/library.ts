import type { LibraryList, LibraryPage, LibraryTrack } from './types';

/** Why a request about the library failed. */
export type LibraryProblem = 'unavailable' | 'failed';

export class LibraryError extends Error {
  constructor(readonly problem: LibraryProblem) {
    super(problem);
  }
}

export function pictureUrl(key: string | null): string | null {
  return key ? `/api/library/picture/${key}` : null;
}

export async function getLists(): Promise<LibraryList[]> {
  const answer = await call<{ items: LibraryList[] }>('/api/library/lists');
  return answer.items;
}

export function getTracks(list: string, offset: number): Promise<LibraryPage> {
  return call<LibraryPage>(`/api/library/tracks?list=${encodeURIComponent(list)}&offset=${offset}`);
}

export function search(query: string, signal?: AbortSignal): Promise<LibraryPage> {
  return call<LibraryPage>(`/api/library/search?q=${encodeURIComponent(query)}`, undefined, signal);
}

/** A whole list (no track), a song inside a list, or one song alone (no list). */
export async function play(list: string | null, track: string | null): Promise<void> {
  await call('/api/library/play', { list, track });
}

/** The song that sounds now, or null if the player has none. */
export async function nowPlaying(): Promise<LibraryTrack | null> {
  const answer = await call<{ item: LibraryTrack | null }>('/api/library/now');
  return answer.item;
}

/** Adds a song at the end of a list. */
export async function addToList(list: string, track: string): Promise<void> {
  await call('/api/library/add', { list, track });
}

export async function queue(track: string): Promise<void> {
  await call('/api/library/queue', { track });
}

/** Returns what the player says the song has now. */
export async function setLiked(track: string, liked: boolean): Promise<boolean> {
  const answer = await call<{ liked: boolean }>('/api/library/like', { track, liked });
  return answer.liked;
}

async function call<T>(path: string, body?: unknown, signal?: AbortSignal): Promise<T> {
  let response: Response;
  try {
    response = await fetch(path, {
      method: body === undefined ? 'GET' : 'POST',
      headers: body === undefined ? undefined : { 'content-type': 'application/json' },
      body: body === undefined ? undefined : JSON.stringify(body),
      cache: 'no-store',
      signal: signal ?? AbortSignal.timeout(20000),
    });
  } catch (error) {
    if (signal?.aborted) {
      throw error;
    }
    throw new LibraryError('failed');
  }
  if (!response.ok) {
    throw new LibraryError(response.status === 503 ? 'unavailable' : 'failed');
  }
  return (response.status === 204 ? undefined : await response.json()) as T;
}
