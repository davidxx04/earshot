/** What the page can offer to put the app on the home screen. */
export type InstallOffer =
  /** Nothing: it is already installed, or the user does not want it. */
  | 'none'
  /** The browser can install it with a button. */
  | 'button'
  /** The browser can, but only from its own menu. */
  | 'menu';

export interface InstallSituation {
  /** The browser said that it is ready to install the app. */
  ready: boolean;
  /** It is already running as an app, outside of the browser. */
  standalone: boolean;
  /** The user closed the offer, or installed the app before. */
  dismissed: boolean;
  phone: boolean;
}

/** Chrome takes a while to be ready, and other browsers never say it, so on a phone the menu is always mentioned. */
export function installOffer({ ready, standalone, dismissed, phone }: InstallSituation): InstallOffer {
  if (standalone || dismissed) {
    return 'none';
  }
  return ready ? 'button' : phone ? 'menu' : 'none';
}
