/**
 * Invisible characters that the hidden input always has at the beginning, so that deleting them tells that the user pressed
 * backspace with nothing typed. The keyboards of Android do not send that key in any other way.
 */
export const FILLER = '​'.repeat(8);

export interface TextChange {
  /** Characters to delete before typing. */
  backspaces: number;
  text: string;
}

/**
 * What has to be typed to go from one text to another. Comparing texts, instead of listening to keys, also works with
 * predictive keyboards, which rewrite the word they are guessing.
 */
export function diffText(before: string, after: string): TextChange {
  const a = [...before];
  const b = [...after];
  let same = 0;
  while (same < a.length && same < b.length && a[same] === b[same]) {
    same++;
  }
  return {
    backspaces: a.length - same,
    text: b.slice(same).join('').replaceAll('​', ''),
  };
}
