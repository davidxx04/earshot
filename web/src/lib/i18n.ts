const en = {
  listen: 'Listen here',
  play: 'Play',
  pause: 'Pause',
  next: 'Next',
  previous: 'Previous',
  like: 'Like',
  unlike: 'Remove like',
  shuffle: 'Shuffle',
  repeat: 'Repeat',
  volume: 'Volume',
  seek: 'Position',
  remoteView: 'Remote view',
  nothingPlaying: 'Nothing playing',
  nothingPlayingHint: 'Start something on your PC. Any app works.',
  likeHint: 'Connect your player via WebNowPlaying to enable likes',
  pausedByConnection: 'Paused because the connection was lost',
  streamingPaused: 'Streaming is paused on the PC',
  stopListening: 'Stop listening',
  audioProblem: 'Audio problem on the PC: {0}',
  loopback: 'The speakers of the PC are sounding too',

  quality: 'Audio quality',
  qualityAuto: 'Auto',
  qualityAutoHint: 'Maximum quality on wifi, High on mobile data or through a relay',
  qualityMax: 'Maximum quality',
  qualityMaxHint: 'Lossless (FLAC)',
  qualityHigh: 'High',
  qualityHighHint: 'Opus 192 kbps',
  qualitySaver: 'Saver',
  qualitySaverHint: 'Opus 96 kbps',
  perHour: '~{0} MB/h',
  measured: 'Now',
  buffer: 'Buffer',
  connection: 'Connection',
  connectionDirect: 'Direct',
  connectionRelayed: 'Relay',
  relayedHint: 'This network does not allow a direct connection, so the sound goes through a relay server. It may cut out more often.',
  restartPending: 'Windows is waiting to restart on the PC. After a restart, Earshot only works when somebody signs in.',

  install: 'Install',
  installTitle: 'Install Earshot',
  installWhy: 'Earshot is used as an app: it opens from your home screen like the rest, full screen.',
  installMenu: 'In the menu ⋮ of the browser, choose "Install app" or "Add to home screen". If you already have it, "Open app".',
  installDone: 'Installed. Open Earshot from your home screen.',

  statusIdle: 'Not listening',
  statusConnecting: 'Connecting',
  statusLive: 'Live',
  statusReconnecting: 'Reconnecting',
  statusOffline: 'No connection',

  source: 'Source',
  sourceAuto: 'Automatic',

  pairTitle: 'Connect to your PC',
  pairHint: 'On the PC, open Earshot from the tray and choose “Connect a phone”. Then scan the QR code with the camera of this phone.',

  offlineTitle: 'Can’t reach your PC',
  offlineHint:
    'Check that the PC is on and has internet, and that this phone has it too. If the PC has restarted, Earshot waits until somebody signs in to Windows.',
  retry: 'Try again',

  close: 'Close',
  keyboard: 'Keyboard',
  enter: 'Enter',
  backspace: 'Backspace',
  escape: 'Esc',
  resetZoom: 'Reset zoom',
  chooseWindow: 'Choose a window',
  noWindows: 'There are no open windows on the PC.',
  remoteConnecting: 'Opening the window…',
  remoteLost: 'Connection lost. Trying again…',
  remoteClosed: 'The window was closed on the PC.',
  remoteNoEncoder: 'The PC cannot capture that window.',
  remoteTaken: 'Another device opened the remote view.',
  remoteLocked: 'The PC is locked. Unlock it there to use the remote view. The sound and the controls still work.',
  changeWindow: 'Change window',
  pictureQuality: 'Picture quality',
  pictureAutoHint: 'High on wifi, Saver on mobile data or through a relay',
  pictureMaxHint: 'Full resolution, for good wifi',
  pictureHighHint: 'Up to 1600 pixels wide, 4 Mbps',
  pictureSaverHint: 'Up to 1280 pixels wide, 1.5 Mbps',
};

export type TextKey = keyof typeof en;

const es: Record<TextKey, string> = {
  listen: 'Escuchar aquí',
  play: 'Reproducir',
  pause: 'Pausar',
  next: 'Siguiente',
  previous: 'Anterior',
  like: 'Me gusta',
  unlike: 'Quitar me gusta',
  shuffle: 'Aleatorio',
  repeat: 'Repetir',
  volume: 'Volumen',
  seek: 'Posición',
  remoteView: 'Vista remota',
  nothingPlaying: 'No suena nada',
  nothingPlayingHint: 'Pon algo en tu PC. Vale cualquier aplicación.',
  likeHint: 'Conecta tu reproductor con WebNowPlaying para tener el me gusta',
  pausedByConnection: 'Pausado porque se perdió la conexión',
  streamingPaused: 'La emisión está pausada en el PC',
  stopListening: 'Dejar de escuchar',
  audioProblem: 'Problema de audio en el PC: {0}',
  loopback: 'También suenan los altavoces del PC',

  quality: 'Calidad de audio',
  qualityAuto: 'Auto',
  qualityAutoHint: 'Calidad máxima con wifi, Alta con datos o por retransmisión',
  qualityMax: 'Calidad máxima',
  qualityMaxHint: 'Sin pérdidas (FLAC)',
  qualityHigh: 'Alta',
  qualityHighHint: 'Opus 192 kbps',
  qualitySaver: 'Ahorro',
  qualitySaverHint: 'Opus 96 kbps',
  perHour: '~{0} MB/h',
  measured: 'Ahora',
  buffer: 'Búfer',
  connection: 'Conexión',
  connectionDirect: 'Directa',
  connectionRelayed: 'Retransmitida',
  relayedHint: 'Esta red no permite una conexión directa, así que el sonido pasa por un servidor intermedio. Puede cortarse más.',
  restartPending: 'Windows tiene pendiente reiniciar en el PC. Tras un reinicio, Earshot no funciona hasta que alguien inicia sesión.',

  install: 'Instalar',
  installTitle: 'Instala Earshot',
  installWhy: 'Earshot se usa como app: se abre desde la pantalla de inicio como las demás, a pantalla completa.',
  installMenu: 'En el menú ⋮ del navegador, elige «Instalar aplicación» o «Añadir a pantalla de inicio». Si ya la tienes, «Abrir aplicación».',
  installDone: 'Instalada. Abre Earshot desde tu pantalla de inicio.',

  statusIdle: 'Sin escuchar',
  statusConnecting: 'Conectando',
  statusLive: 'En directo',
  statusReconnecting: 'Reconectando',
  statusOffline: 'Sin conexión',

  source: 'Fuente',
  sourceAuto: 'Automática',

  pairTitle: 'Conecta con tu PC',
  pairHint: 'En el PC, abre Earshot desde la bandeja y elige “Conectar un móvil”. Después escanea el QR con la cámara de este móvil.',

  offlineTitle: 'No se puede contactar con el PC',
  offlineHint:
    'Comprueba que el PC está encendido y con internet, y que este móvil también lo tiene. Si el PC se ha reiniciado, Earshot espera a que alguien inicie sesión en Windows.',
  retry: 'Reintentar',

  close: 'Cerrar',
  keyboard: 'Teclado',
  enter: 'Intro',
  backspace: 'Borrar',
  escape: 'Esc',
  resetZoom: 'Quitar zoom',
  chooseWindow: 'Elige una ventana',
  noWindows: 'No hay ventanas abiertas en el PC.',
  remoteConnecting: 'Abriendo la ventana…',
  remoteLost: 'Conexión perdida. Reintentando…',
  remoteClosed: 'La ventana se ha cerrado en el PC.',
  remoteNoEncoder: 'El PC no puede capturar esa ventana.',
  remoteTaken: 'Otro dispositivo ha abierto la vista remota.',
  remoteLocked: 'El PC está bloqueado. Desbloquéalo allí para usar la vista remota. El sonido y los controles siguen funcionando.',
  changeWindow: 'Cambiar de ventana',
  pictureQuality: 'Calidad de imagen',
  pictureAutoHint: 'Alta con wifi, Ahorro con datos o por retransmisión',
  pictureMaxHint: 'Resolución completa, para una buena wifi',
  pictureHighHint: 'Hasta 1600 píxeles de ancho, 4 Mbps',
  pictureSaverHint: 'Hasta 1280 píxeles de ancho, 1,5 Mbps',
};

export function pickLanguage(language: string | undefined): 'en' | 'es' {
  return language?.toLowerCase().startsWith('es') ? 'es' : 'en';
}

export const language = pickLanguage(globalThis.navigator?.language);

/** Text in the language of the browser. `{0}` is replaced with the first value. */
export function t(key: TextKey, ...values: (string | number)[]): string {
  const text = (language === 'es' ? es : en)[key];
  return values.reduce<string>((result, value, index) => result.replace(`{${index}}`, String(value)), text);
}

export const dictionaries = { en, es };
