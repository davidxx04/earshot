import { fileURLToPath } from 'node:url';
import { svelte } from '@sveltejs/vite-plugin-svelte';
import { defineConfig } from 'vite';

const here = (path: string) => fileURLToPath(new URL(path, import.meta.url));

// The settings panel of the PC.
export default defineConfig({
  root: here('./admin'),
  publicDir: false,
  plugins: [svelte({ configFile: here('./svelte.config.js') })],
  build: { target: 'es2022', outDir: here('./dist-admin'), emptyOutDir: true, assetsInlineLimit: 0 },
});
