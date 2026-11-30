export type QualityName = 'max' | 'high' | 'saver';
export type QualitySetting = 'auto' | QualityName;

export interface Quality {
  mime: string;
  /** Seconds of audio to keep buffered. */
  target: number;
  megabytesPerHour: number;
  codec: string;
}

/** The target is also the delay: what is buffered is what has not been heard yet. FLAC needs more data for the same time. */
export const QUALITIES: Record<QualityName, Quality> = {
  max: { mime: 'audio/mp4; codecs="flac"', target: 1.5, megabytesPerHour: 380, codec: 'FLAC' },
  high: { mime: 'audio/mp4; codecs="opus"', target: 1, megabytesPerHour: 85, codec: 'Opus 192' },
  saver: { mime: 'audio/mp4; codecs="opus"', target: 1, megabytesPerHour: 45, codec: 'Opus 96' },
};

export const QUALITY_SETTINGS: QualitySetting[] = ['auto', 'max', 'high', 'saver'];

export function isQualitySetting(value: unknown): value is QualitySetting {
  return QUALITY_SETTINGS.includes(value as QualitySetting);
}

/** Connections that usually cost money. Unknown (as on desktop browsers) counts as wifi. */
export function isMetered(connectionType: string | undefined, saveData = false): boolean {
  return saveData || connectionType === 'cellular' || connectionType === 'wimax' || connectionType === 'bluetooth';
}

/** Auto means lossless on wifi, and Opus 192 on mobile data or when the connection has to go through a relay. */
export function resolveQuality(setting: QualitySetting, limited: boolean): QualityName {
  if (setting !== 'auto') {
    return setting;
  }
  return limited ? 'high' : 'max';
}

/** For the remote view, Auto means High on wifi and Saver on mobile data or through a relay. Maximum only when chosen. */
export function resolveVideoQuality(setting: QualitySetting, limited: boolean): QualityName {
  if (setting !== 'auto') {
    return setting;
  }
  return limited ? 'saver' : 'high';
}
