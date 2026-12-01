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
  it('shows the code of the PC as soon as phones can find it, and then the end', () => {
    expect(phoneStep({ reachable: true, paired: false })).toBe('pair');
    expect(phoneStep({ reachable: true, paired: true })).toBe('done');
  });

  it('first of all the PC has to be online', () => {
    expect(phoneStep({ reachable: false, paired: false })).toBe('pc');
  });
});
