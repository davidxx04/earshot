import { chromium, devices } from '@playwright/test';
import { readFileSync } from 'node:fs';
const data = process.env.DATA;
const token = readFileSync(`${data}/admin-token`, 'utf8').trim();
const admin = async (m, p) => (await fetch(`http://127.0.0.1:47902/api${p}`, { method: m, headers: { authorization: `Bearer ${token}` } }));
const link = await (await admin('POST', '/pairing/link')).json();
const browser = await chromium.launch({ args: ['--mute-audio'] });
const context = await browser.newContext({ ...devices['Pixel 7'], locale: 'en-US' });
const page = await context.newPage();
await page.goto(link.url);
await page.getByTestId('status').waitFor();
await page.getByTestId('listen').click();
await page.waitForTimeout(3000);
console.log('listeners while playing', (await (await admin('GET', '/status')).json()).listeners);
const t = Date.now();
await page.close();
for (let i = 0; i < 16; i++) { await new Promise(r => setTimeout(r, 1000)); const n = (await (await admin('GET', '/status')).json()).listeners; if (n === 0) { console.log('gone after', Date.now() - t, 'ms'); break; } }
await browser.close();
