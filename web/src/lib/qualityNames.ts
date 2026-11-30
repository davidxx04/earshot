import type { TextKey } from './i18n';
import type { QualitySetting } from './quality';

/** The same names for the sound and for the picture. What each one means in numbers is only shown when choosing. */
export const qualityNames: Record<QualitySetting, TextKey> = {
  auto: 'qualityAuto',
  max: 'qualityMax',
  high: 'qualityHigh',
  saver: 'qualitySaver',
};
