// Draws every icon from public/icons/icon.svg: PNGs for the PWA and .ico files for the Windows program.
// Run it with "npm run icons" after changing the SVG. The results are committed.
import { mkdir, readFile, writeFile } from 'node:fs/promises';
import { fileURLToPath } from 'node:url';
import { chromium } from '@playwright/test';
import { logoFor } from '../src/lib/logo.ts';

const here = (path) => fileURLToPath(new URL(path, import.meta.url));
const svg = await readFile(here('../public/icons/icon.svg'), 'utf8');

// Maskable icons are cropped by the launcher, so the drawing is smaller and the background has no corners.
const maskable = svg.replace(' rx="116"', '').replace('scale(.34)', 'scale(.26)');
// The tray icon has no background: it goes straight on the taskbar, in one color that tells the state.
const tray = (color) => svg.replace(/<rect[^>]*>/, '').replace('scale(.34)', 'scale(.45)').replace(/url\(#[abc]\)/g, color);

const browser = await chromium.launch();
const page = await browser.newPage();

async function png(source, size) {
  await page.setViewportSize({ width: size, height: size });
  await page.setContent(`<style>*{margin:0}svg{display:block;width:${size}px;height:${size}px}</style>${source}`);
  return page.screenshot({ omitBackground: true, clip: { x: 0, y: 0, width: size, height: size } });
}

/** An .ico is a list of PNGs with a small index. */
async function ico(source) {
  const sizes = [16, 20, 24, 32, 48, 64, 256];
  const images = [];
  for (const size of sizes) {
    images.push(await png(source, size));
  }
  const header = Buffer.alloc(6 + 16 * sizes.length);
  header.writeUInt16LE(1, 2);
  header.writeUInt16LE(sizes.length, 4);
  let offset = header.length;
  sizes.forEach((size, i) => {
    const at = 6 + 16 * i;
    header.writeUInt8(size % 256, at);
    header.writeUInt8(size % 256, at + 1);
    header.writeUInt16LE(1, at + 4);
    header.writeUInt16LE(32, at + 6);
    header.writeUInt32LE(images[i].length, at + 8);
    header.writeUInt32LE(offset, at + 12);
    offset += images[i].length;
  });
  return Buffer.concat([header, ...images]);
}

const web = here('../public/icons/');
const host = here('../../host/src/Earshot.Host/Assets/');
await mkdir(host, { recursive: true });
await writeFile(`${web}icon-192.png`, await png(svg, 192));
await writeFile(`${web}icon-512.png`, await png(svg, 512));
await writeFile(`${web}icon-maskable-512.png`, await png(maskable, 512));
await writeFile(`${host}earshot.ico`, await ico(svg));
await writeFile(`${host}tray-idle.ico`, await ico(tray('#b4b9c0')));
await writeFile(`${host}tray-listening.ico`, await ico(tray('#9cc3fc')));
await writeFile(`${host}tray-remote.ico`, await ico(tray('#ff6b5e')));
await browser.close();

// The landing page: the icon as its tab icon, and the swooshes alone as the pages draw them, dark metal for a light page
// and light metal for a dark one.
const site = here('../../site/');
await writeFile(`${site}icon.svg`, svg);
await writeFile(`${site}logo.svg`, logoFor(svg, 'light'));
await writeFile(`${site}logo-on-dark.svg`, logoFor(svg, 'dark'));
