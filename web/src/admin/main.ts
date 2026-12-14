import '@fontsource-variable/fraunces/full.css';
import '@fontsource-variable/hanken-grotesk/wght.css';
import '@fontsource-variable/martian-mono/wght.css';
import './admin.css';
import { mount } from 'svelte';
import { language } from '../lib/i18n';
import App from './App.svelte';

document.documentElement.lang = language;

mount(App, { target: document.getElementById('app')! });
