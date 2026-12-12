export type QualityName = 'max' | 'high' | 'saver';
export type QualitySetting = 'auto' | QualityName;

export interface Quality {
  mime: string;
  /** Seconds of audio buffered at first, which is also the delay. Each stall raises it, up to `target`. */
  fastTarget: number;
  /** Seconds of audio buffered on a network that stalls. */
  target: number;
  megabytesPerHour: number;
  codec: string;
}

/** The target is also the delay: what is buffered is what has not been heard yet. FLAC needs more data for the same time. */
export const QUALITIES: Record<QualityName, Quality> = {
  max: { mime: 'audio/mp4; codecs="flac"', fastTarget: 0.8, target: 1.5, megabytesPerHour: 380, codec: 'FLAC' },
  high: { mime: 'audio/mp4; codecs="opus"', fastTarget: 0.5, target: 1, megabytesPerHour: 85, codec: 'Opus 192' },
  saver: { mime: 'audio/mp4; codecs="opus"', fastTarget: 0.5, target: 1, megabytesPerHour: 45, codec: 'Opus 96' },
};

/** The choices for the picture of the remote view. */
export const QUALITY_SETTINGS: QualitySetting[] = ['auto', 'max', 'high', 'saver'];

/** The choices for the sound. It is High unless the user chooses another one, whatever the network. */
export const AUDIO_QUALITIES: QualityName[] = ['max', 'high', 'saver'];

/** The saved choice for the sound. Anything else, like the old "auto", is High. */
export function audioQualityFrom(saved: string | null): QualityName {
  return AUDIO_QUALITIES.includes(saved as QualityName) ? (saved as QualityName) : 'high';
}

export function isQualitySetting(value: unknown): value is QualitySetting {
  return QUALITY_SETTINGS.includes(value as QualitySetting);
}

/** Connections that usually cost money. Unknown (as on desktop browsers) counts as wifi. */
export function isMetered(connectionType: string | undefined, saveData = false): boolean {
  return saveData || connectionType === 'cellular' || connectionType === 'wimax' || connectionType === 'bluetooth';
}

/** For the remote view, Auto means High on wifi and Saver on mobile data or through a relay. Maximum only when chosen. */
export function resolveVideoQuality(setting: QualitySetting, limited: boolean): QualityName {
  if (setting !== 'auto') {
    return setting;
  }
  return limited ? 'saver' : 'high';
}
