import { describe, expect, it } from 'vitest';
import { installStep } from '../src/lib/install';
import { phoneStep } from '../src/lib/phoneSteps';

describe('installStep', () => {
  const browser = { ready: false, standalone: false, installed: false, phone: true, automated: false };

  it('on a phone the browser only installs: with a button when it is ready, from its menu until then', () => {
    expect(installStep({ ...browser, ready: true })).toBe('button');
    expect(installStep(browser)).toBe('menu');
  });

  it('after installing, it says to open it from the home screen', () => {
    expect(installStep({ ...browser, installed: true })).toBe('installed');
  });

  it('the app, a computer and the tests see everything', () => {
    expect(installStep({ ...browser, standalone: true })).toBe('app');
    expect(installStep({ ...browser, phone: false })).toBe('app');
    expect(installStep({ ...browser, automated: true })).toBe('app');
  });
});

describe('phoneStep', () => {
  const start = { reachable: true, phoneOnline: false, skipped: false, paired: false };

  it('goes from Tailscale to the code of the PC and to the end', () => {
    expect(phoneStep(start)).toBe('tailscale');
    expect(phoneStep({ ...start, phoneOnline: true })).toBe('pair');
    expect(phoneStep({ ...start, phoneOnline: true, paired: true })).toBe('done');
  });

  it('does not insist on Tailscale', () => {
    expect(phoneStep({ ...start, skipped: true })).toBe('pair');
  });

  it('first of all the PC has to be ready', () => {
    expect(phoneStep({ ...start, reachable: false, phoneOnline: true })).toBe('pc');
  });
});
