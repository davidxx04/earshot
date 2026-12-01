import type { SetupStep } from './api';
import type { AdminKey } from './texts';

const titles: Record<string, AdminKey> = {
  program: 'titleProgram',
  ffmpeg: 'titleFfmpeg',
  tailscale: 'titleTailscale',
  'tailscale-sign-in': 'titleSignIn',
  startup: 'titleStartup',
  cable: 'titleCable',
  cable16: 'titleCable16',
  firewall: 'titleFirewall',
  serve: 'titleServe',
};

/** The name of a step in the language of the panel, or the one the host gives. */
export const titleKey = (step: SetupStep): AdminKey | null => titles[step.id] ?? null;

/** The step to look at: the one that runs, or else the first one that waits for the user or failed. */
export function currentStep(steps: SetupStep[]): SetupStep | null {
  return steps.find((s) => s.state === 'running') ?? steps.find((s) => s.state === 'needsUser' || s.state === 'failed') ?? null;
}

/** What the user has to do for this step right now, in words to follow without thinking. Null when there is nothing to do. */
export function askFor(step: SetupStep): AdminKey | null {
  switch (step.state) {
    case 'running':
      switch (step.id) {
        case 'tailscale':
          return 'askWindowsPrompt';
        case 'tailscale-sign-in':
          return 'askSignIn';
        case 'cable':
          return 'askCable';
        case 'cable16':
        case 'firewall':
          return 'askWindowsPrompt';
        case 'serve':
          return step.link ? 'askServe' : null;
        default:
          return null;
      }
    case 'needsUser':
      switch (step.id) {
        case 'tailscale-sign-in':
          return 'askSignInAgain';
        case 'serve':
          return 'askServeAgain';
        case 'cable':
          return step.link ? 'askByHand' : 'askRestart';
        default:
          return step.link ? 'askByHand' : 'askContinue';
      }
    case 'failed':
      return 'askFailed';
    default:
      return null;
  }
}

/** The driver asks for a restart, and the panel offers to do it. */
export const needsRestart = (step: SetupStep) => step.id === 'cable' && step.state === 'needsUser' && !step.link;
