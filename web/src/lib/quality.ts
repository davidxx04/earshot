export type QualityName = 'max' | 'high' | 'saver';
export type QualitySetting = 'auto' | QualityName;

export interface Quality {
  mime: string;
  /** Seconds of audio to keep buffered. */
  target: number;
  megabytesPerHour: number;
  codec: string;
}

export const QUALITIES: Record<QualityName, Quality> = {
  max: { mime: 'audio/mp4; codecs="flac"', target: 3, megabytesPerHour: 380, codec: 'FLAC' },
  high: { mime: 'audio/mp4; codecs="opus"', target: 2, megabytesPerHour: 85, codec: 'Opus 192' },
  saver: { mime: 'audio/mp4; codecs="opus"', target: 2, megabytesPerHour: 45, codec: 'Opus 96' },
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
