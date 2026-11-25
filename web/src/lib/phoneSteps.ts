/** Where the user is on the way to having the phone connected. */
export type PhoneStep =
  /** This PC is not reachable from a phone yet. */
  | 'pc'
  /** The phone has to get Tailscale and sign in. */
  | 'tailscale'
  /** Scan the code of this PC. */
  | 'pair'
  | 'done';

export interface PhoneSituation {
  /** This PC has an address inside the tailnet. */
  reachable: boolean;
  /** Some phone is connected to the tailnet right now. */
  phoneOnline: boolean;
  /** The user says that the phone already has Tailscale. */
  skipped: boolean;
  /** A phone has been paired since the page was opened. */
  paired: boolean;
}

export function phoneStep({ reachable, phoneOnline, skipped, paired }: PhoneSituation): PhoneStep {
  if (paired) {
    return 'done';
  }
  if (!reachable) {
    return 'pc';
  }
  return phoneOnline || skipped ? 'pair' : 'tailscale';
}
