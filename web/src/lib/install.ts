/**
 * What the phone shows depending on where the page runs. On a phone Earshot is only used as an installed app: the browser only
 * installs it, so there is one way of using it.
 */
export type InstallStep =
  /** Running as an app, on a computer (while developing) or under automation: everything is shown. */
  | 'app'
  /** In the browser of a phone, which can install it with a button. */
  | 'button'
  /** In the browser of a phone, which installs it from its own menu. */
  | 'menu'
  /** Just installed from this page: it opens from the home screen. */
  | 'installed';

export interface InstallSituation {
  /** The browser said that it is ready to install the app. */
  ready: boolean;
  /** It is running as an app, outside of the browser. */
  standalone: boolean;
  /** The browser said that the app was installed. */
  installed: boolean;
  phone: boolean;
  /** Driven by a test, which uses the app in the browser. */
  automated: boolean;
}

/** Chrome takes a while to be ready, and other browsers never say it, so until then the menu is explained. */
export function installStep({ ready, standalone, installed, phone, automated }: InstallSituation): InstallStep {
  if (standalone || !phone || automated) {
    return 'app';
  }
  if (installed) {
    return 'installed';
  }
  return ready ? 'button' : 'menu';
}
