import { installOffer } from '../lib/install';

const DISMISSED_KEY = 'earshot.installDismissed';

/** Only Chromium browsers have it. */
interface BeforeInstallPromptEvent extends Event {
  prompt(): Promise<{ outcome: 'accepted' | 'dismissed' }>;
}

/** Offers to install the app, with the dialog of the browser. */
class Installer {
  private prompt = $state.raw<BeforeInstallPromptEvent | null>(null);
  private dismissed = $state(localStorage.getItem(DISMISSED_KEY) !== null);
  private readonly standalone = matchMedia('(display-mode: standalone)').matches;
  private readonly phone = /Android/.test(navigator.userAgent);

  readonly offer = $derived(
    installOffer({ ready: this.prompt !== null, standalone: this.standalone, dismissed: this.dismissed, phone: this.phone }),
  );

  /** The event may come before anything is on the screen, so this is called first of all. */
  listen(): void {
    addEventListener('beforeinstallprompt', (event) => {
      event.preventDefault(); // no banner of the browser: there is a button for it
      this.prompt = event as BeforeInstallPromptEvent;
    });
    addEventListener('appinstalled', () => this.dismiss());
  }

  async install(): Promise<void> {
    const prompt = this.prompt;
    this.prompt = null; // it can only be used once
    await prompt?.prompt();
  }

  dismiss(): void {
    this.dismissed = true;
    localStorage.setItem(DISMISSED_KEY, '1');
  }
}

export const installer = new Installer();
