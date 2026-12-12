/** "Artist – Album", or whichever of the two there is. */
export function credits(artist: string | null | undefined, album: string | null | undefined): string {
  return [artist, album].filter(Boolean).join(' – ');
}
