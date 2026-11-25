import '@fontsource-variable/sofia-sans/wght.css';
import '@fontsource-variable/sofia-sans-extra-condensed/wght.css';
import '@fontsource-variable/martian-mono/wght.css';
import './app.css';
import { mount } from 'svelte';
import { registerSW } from 'virtual:pwa-register';
import App from './App.svelte';
import { installer } from './installer.svelte';
import { app } from './store.svelte';
import { language } from '../lib/i18n';

document.documentElement.lang = language;
installer.listen();
registerSW({ immediate: true, onNeedReload: () => app.onNewVersion() });

mount(App, { target: document.getElementById('app')! });
