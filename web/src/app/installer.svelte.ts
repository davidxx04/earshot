import { installStep } from '../lib/install';

/** Only Chromium browsers have it. */
interface BeforeInstallPromptEvent extends Event {
  prompt(): Promise<{ outcome: 'accepted' | 'dismissed' }>;
}

/** Installs the app, with the dialog of the browser. */
class Installer {
  private prompt = $state.raw<BeforeInstallPromptEvent | null>(null);
  private installed = $state(false);
  private readonly standalone = ['standalone', 'fullscreen', 'minimal-ui'].some((mode) => matchMedia(`(display-mode: ${mode})`).matches);
  private readonly phone = /Android/.test(navigator.userAgent);

  readonly step = $derived(
    installStep({
      ready: this.prompt !== null,
      standalone: this.standalone,
      installed: this.installed,
      phone: this.phone,
      automated: navigator.webdriver,
    }),
  );

  /** The event may come before anything is on the screen, so this is called first of all. */
  listen(): void {
    addEventListener('beforeinstallprompt', (event) => {
      event.preventDefault(); // no banner of the browser: the page has its own button
      this.prompt = event as BeforeInstallPromptEvent;
    });
    addEventListener('appinstalled', () => (this.installed = true));
  }

  async install(): Promise<void> {
    const prompt = this.prompt;
    this.prompt = null; // it can only be used once
    await prompt?.prompt();
  }
}

export const installer = new Installer();
