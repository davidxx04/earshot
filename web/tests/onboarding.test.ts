import { describe, expect, it } from 'vitest';
import { installOffer } from '../src/lib/install';
import { phoneStep } from '../src/lib/phoneSteps';

describe('installOffer', () => {
  const phone = { ready: false, standalone: false, dismissed: false, phone: true };

  it('is a button when the browser is ready', () => {
    expect(installOffer({ ...phone, ready: true })).toBe('button');
    expect(installOffer({ ...phone, ready: true, phone: false })).toBe('button');
  });

  it('is the menu while the browser is not ready, only on phones', () => {
    expect(installOffer(phone)).toBe('menu');
    expect(installOffer({ ...phone, phone: false })).toBe('none');
  });

  it('is nothing when it is installed or not wanted', () => {
    expect(installOffer({ ...phone, ready: true, standalone: true })).toBe('none');
    expect(installOffer({ ...phone, ready: true, dismissed: true })).toBe('none');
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
