import '@fontsource-variable/anybody/standard.css';
import '@fontsource-variable/azeret-mono/wght.css';
import './app.css';
import { mount } from 'svelte';
import { registerSW } from 'virtual:pwa-register';
import App from './App.svelte';
import { installer } from './installer.svelte';
import { app } from './store.svelte';
import { language } from '../lib/i18n';

document.documentElement.lang = language;
// A long press is the menu of a song, not the menu of the browser (copy the picture, search the text...). Text fields keep theirs.
document.addEventListener('contextmenu', (event) => {
  if (!(event.target instanceof HTMLInputElement || event.target instanceof HTMLTextAreaElement)) {
    event.preventDefault();
  }
});
installer.listen();
registerSW({ immediate: true, onNeedReload: () => app.onNewVersion() });

mount(App, { target: document.getElementById('app')! });
