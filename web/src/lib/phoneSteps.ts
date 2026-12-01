/** Where the user is on the way to having the phone connected. */
export type PhoneStep =
  /** Phones cannot find this PC yet: it is not in its room of the introduction server. */
  | 'pc'
  /** Scan the code of this PC. */
  | 'pair'
  | 'done';

export interface PhoneSituation {
  /** This PC is waiting in its room of the introduction server, so a phone can find it. */
  reachable: boolean;
  /** A phone has been paired since the page was opened. */
  paired: boolean;
}

export function phoneStep({ reachable, paired }: PhoneSituation): PhoneStep {
  if (paired) {
    return 'done';
  }
  return reachable ? 'pair' : 'pc';
}
