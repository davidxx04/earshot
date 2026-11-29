import { describe, expect, it } from 'vitest';
import type { SetupState, SetupStep } from '../src/admin/api';
import { askFor, currentStep, needsRestart } from '../src/admin/setupGuide';

const step = (id: string, state: SetupState, link: string | null = null): SetupStep => ({
  id,
  title: id,
  plan: '',
  state,
  message: '',
  link,
});

describe('currentStep', () => {
  it('is the one that runs, even if an earlier one waits', () => {
    expect(currentStep([step('a', 'needsUser'), step('b', 'running')])?.id).toBe('b');
  });

  it('is else the first one that waits or failed', () => {
    expect(currentStep([step('a', 'done'), step('b', 'failed'), step('c', 'needsUser')])?.id).toBe('b');
  });

  it('is nothing when there is nothing to do', () => {
    expect(currentStep([step('a', 'done'), step('b', 'missing')])).toBeNull();
  });
});

describe('askFor', () => {
  it('says what Windows and the browser will ask while a step runs', () => {
    expect(askFor(step('tailscale', 'running'))).toBe('askWindowsPrompt');
    expect(askFor(step('tailscale-sign-in', 'running'))).toBe('askSignIn');
    expect(askFor(step('cable', 'running'))).toBe('askCable');
    expect(askFor(step('ffmpeg', 'running'))).toBeNull();
  });

  it('asks to enable Serve only when its page is open', () => {
    expect(askFor(step('serve', 'running'))).toBeNull();
    expect(askFor(step('serve', 'running', 'https://login.example/f/serve'))).toBe('askServe');
    expect(askFor(step('serve', 'needsUser', 'https://login.example/f/serve'))).toBe('askServeAgain');
  });

  it('tells a restart of the driver apart from a download by hand', () => {
    expect(askFor(step('cable', 'needsUser'))).toBe('askRestart');
    expect(needsRestart(step('cable', 'needsUser'))).toBe(true);
    expect(askFor(step('cable', 'needsUser', 'https://vb.example'))).toBe('askByHand');
    expect(needsRestart(step('cable', 'needsUser', 'https://vb.example'))).toBe(false);
  });

  it('always says something when it failed', () => {
    expect(askFor(step('program', 'failed'))).toBe('askFailed');
  });
});
