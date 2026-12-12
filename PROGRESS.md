# Progress

Working memory of the build. Every milestone is **DONE** (with evidence) or **BLOCKED** (with the reason).

## S. Machine setup: BLOCKED (partly done)

Checked at the start of the unattended session with `scripts/setup-dev.ps1 -CheckOnly`:

```
Already there:  .NET SDK 10.0.400, Node.js v24.15.0, Git 2.48.1
Missing:        FFmpeg, Tailscale, Virtual audio cable
```

- The goal said this phase was finished. It was not: the folder only had the private context file, and the tools above were
  missing.
- Done without touching the system: `scripts/setup-dev.ps1`, `docs/PLAYER-BRIDGE.md` (from the source of a real integration)
  and the private scripts and notes in `local/`.
- **Blocked:** installing FFmpeg, Tailscale and the cable, and enabling the player integration. They need a person in front
  of the PC (permission prompts, a driver, a browser sign-in, restarting the media app).
- **Way forward used:** an FFmpeg binary from an npm package in `local/` (see DECISIONS.md), and fakes for the cable,
  Tailscale and the player.

## M0. Base and spikes: DONE

- Repository, `.gitignore`, forbidden words check with `pre-commit` and `commit-msg` hooks, CLAUDE.md, DECISIONS.md.
- The check was tried both ways: a staged file and a commit message with a forbidden word fail (exit 1), a clean tree passes.
- Five spikes, with their numbers in [docs/DECISIONS.md](docs/DECISIONS.md#m0-spikes).
- `dotnet build host/Earshot.sln`: 0 warnings, 0 errors.

## M1. Audio end to end: DONE

Capture (cable, loopback or test source) → silence filler → one FFmpeg per quality → fMP4 fragments → every listener.
Phone app with Media Source Extensions, quality selector, reconnection, jump to live and Media Session.

| Command | Result |
|---|---|
| `scripts/build.ps1 -Test` | web: 28 tests passed. .NET: 44 tests passed. 0 warnings |
| `npx playwright test audio.spec.ts` | 7 passed: 30 s of each quality with `currentTime` advancing every second and 0 `waiting` events, quality change, reconnection after losing the network, jump to live, stop |

Measured in those tests: Maximum 3.4 s of buffer, High 200 kbps and 2.1 s, Saver 112 kbps and 2.1 s (the tone of the test source
compresses far better than music in FLAC).

## M2. Now playing and controls: DONE

Player bridge, Windows media controls, router, likes, covers, sessions, Media Session handlers, keep-alive while paused, and
the automatic pause.

| Command | Result |
|---|---|
| `dotnet test host/Earshot.sln` | 159 passed. Protocol, router, bridge with a fake player (every order, like both ways, several players, broken messages, covers, port in use), presence machine, output switching, and a dead phone noticed by the keep-alive |
| `dotnet test --filter SystemMedia` | 2 passed: reads, pauses, plays and skips the session of `Earshot.TestPlayer`, our own player. No real session received any order |
| `npx playwright test media.spec.ts` | 11 passed: like from the phone and back, refused like, every control, 12 s paused with the stream alive, lock screen handlers, interruption by the system, fallback without like, automatic pause explained and resumed |

## M3. PC program and security: DONE

Tray icon, settings panel on its own port, pairing with QR and code, device tokens, guards on every public endpoint, Tailscale
detection and route creation (never run for real), start with Windows, power, output switching and "Undo setup".

| Command | Result |
|---|---|
| `dotnet test host/Earshot.sln` | 301 passed. Without a token every endpoint answers 401, wrong origins and hosts 403/421, pairing (expiry, single use, attempts, rate limit), the three ports listen only on 127.0.0.1 and refuse connections to the LAN addresses, admin port closed to phones, routes, consent link, undo |
| `npx playwright test admin.spec.ts` | 9 passed: token, QR and code pairing from a phone, revoking disconnects it, settings, assistant, log, offline screen |
| `Earshot.exe --safe` with tray | Process alive, `/health` answers `{"status":"ok"}`, and Explorer registered one tray icon with the tooltip "Earshot: Nobody listening" |

Real `tailscale serve`, `Run` key, power and output changes were **not** executed: they run against fakes. See TESTING.md.

## M4. Remote view: DONE

Window picker, capture of the client area, H.264 with a probed encoder, WebCodecs, gestures, keyboard, input limited to the window,
display wake-up, and pause in the background.

| Command | Result |
|---|---|
| `dotnet test host/Earshot.sln` | 363 passed. Coordinates at 100/125/150/200 % and with monitors on the left and above, wheel, frame gate, FLV reader, messages, power |
| `npm test --prefix web` | 59 passed. Gesture recognizer, zoom and viewport, text differences |
| `npx playwright test remote.spec.ts` | 21 passed against `Earshot.TestWindow`, a window of our own over a "sentinel" window. Frames decoded (right color), tap = click (also in the corners of a small button), double tap, long press, scroll, text with accents and emoji, zoom, resize, minimized, off screen, closed, second phone, JPEG fallback, DPI-unaware window |

- **Zero events outside of the window:** checked after every test on the sentinel, including messages written by hand with coordinates outside.
- Real display: 125 % DPI. Encoder chosen on this PC: `h264_nvenc`.
- Waking a display that is off cannot be tested without a person: it is in TESTING.md.

## M5. Packaging and first run: DONE

`scripts/publish.ps1`, `install.ps1`, the assistant with "Install everything" and dry run, logs, README, HOW-IT-WORKS, ARCHITECTURE, SECURITY
and TESTING.

| Command | Result |
|---|---|
| `scripts/publish.ps1` | One `Earshot.exe` of 66.7 MB and its SHA-256. Smoke test: `/health` answers `{"status":"ok"}`, the phone app, manifest, service worker and panel are served, the API answers 401 without a token |
| `Earshot.exe setup --dry-run` (inside publish.ps1) | Lists the 6 steps. `%APPDATA%\Earshot`, `%LOCALAPPDATA%\Earshot` and the `Run` key are compared before and after: nothing changed |
| `install.ps1` against a local server, with stubs | Good hash: installed, shortcut and start. Wrong hash: stops and deletes the download |
| Windows PowerShell 5.1 parser on every script | 0 syntax errors |

"Install everything" was **not** run for real (it installs programs and a driver): see "Para Davinson". The one-line installer needs a
published release.

## M6. MCP: DONE

`Earshot.exe mcp`, an MCP server over stdio with the official C# SDK, that talks to the running host through the admin API with its token.

| Command | Result |
|---|---|
| `dotnet test --filter Mcp` | 4 passed, against the real `Earshot.exe mcp`: `initialize`, `tools/list` (8 tools), `get_status`, every order reaching the fake player, sessions, and a clear error when the host is not running |

## M7. Final review: DONE

A subagent with a clean context reviewed everything against the specification. It found no forbidden words and nothing harmful out of scope,
and reported 5 high, 9 medium and 10 low findings. All of them were correctness problems, and all were fixed:

| Finding | Fix | Test |
|---|---|---|
| Removing a phone could leave it connected after an earlier connection had ended, and abort "Undo setup" | `ConnectionLifetime` unsubscribes when each connection ends | `Revoking_works_after_other_connections_of_the_phone_have_ended` |
| Some device errors (microphone privacy, for example) ended the program from a timer | Any error is caught, shown and retried, and the failed device is released | `AudioHubTests` |
| One failure in the output or the player disabled the automatic pause and the output restore for good, also on exit | Each action and each step of closing is independent | `A_failure_of_windows_does_not_stop_the_rest` |
| Connections that hang instead of failing were never retried (what happens inside a VPN without signal) | Silence watch on the audio, the state and the remote view | `recovers when the signal is lost without anything failing`, with a proxy that goes silent |
| Reconnections threw away audio that could still be played, and happened with every change of speed of the network | The buffer is replaced when the new connection answers, and only another kind of network reconnects | `changes quality without stopping`: 0 interruptions |
| After a suspend, hours of silence were generated | At most one second | `After_the_pc_has_been_asleep...` |
| A cover that cannot be read discarded the whole update (title and state) | It only loses the cover | Read by hand |
| FFmpeg that ends at once was started all the time, without a visible error | Backoff and error | `An_ffmpeg_that_ends_at_once...` |
| An output that was unplugged left the PC on the silent cable, and roles chosen by the user were ignored | Another output, and role by role | `If_the_previous_output_was_unplugged...`, `Only_the_roles...` |
| A bridge port reserved by Windows stopped the program | Same fallback as a port in use | Read by hand |
| A new version of the app reloaded the page while listening | It waits until nobody listens | Read by hand |
| An old WebSocket dying closed the new streams | Only when it is the last one | `With_two_sockets...` |
| The remote view could stay open without a screen, or opening for ever | Attempts are numbered, and errors have a screen | Read by hand |
| After losing the pairing, the phone still counted as a listener | It stops listening | Read by hand |
| Low: new session of the same app, order of notifications, uncaught errors in the remote view, MagicDNS name while Tailscale starts, errors not pushed, misleading notice after stopping by hand, route that leads somewhere else, no default browser | Fixed | Where it made sense |

Final run of everything, after the fixes:

| Command | Result |
|---|---|
| `dotnet test host/Earshot.sln` | 383 passed, 0 failed, 0 skipped |
| `npm run build --prefix web` | 433 files checked, 0 errors, 0 warnings; both apps built |
| `npm test --prefix web` | 62 passed |
| `npm run e2e --prefix web` | audio 8, media 11, admin 9 and remote view 22: 50 passed |
| `scripts/publish.ps1` | `Earshot.exe` of 66.7 MB, smoke test passed, dry run changes nothing |
| `scripts/check-forbidden-words.ps1` | passed |

About the end to end tests of the remote view: in some passes one or two failed while somebody was using the PC. A trace showed the test window
being dragged across the screen, which no test does. One of those failures (the minimized window) also led to a change: frames that do not have the
whole client area are now skipped, so taps cannot land in the wrong place while a window is being restored. With the final code and nobody using the
PC, 22 of 22 passed, and `remembers`, `outside of every monitor` and `changes size` passed 10 times in a row each.

Also measured: after a signal that was lost without anything failing, the audio is back 1.9–6.5 s after it returns.

## M8. Installing without friction: DONE

Asked for after M7: one exe, accept what has to be accepted, scan, and that is all. The assistant copies the program to its place, downloads
FFmpeg by itself and installs the driver without its window. The panel guides the phone step by step, and the phone has an *Install* button. The
phone also knows if the PC is locked, if the connection goes through a relay and if Windows is waiting to restart.

| Command | Result |
|---|---|
| `dotnet test host/Earshot.sln` | 415 passed, 0 failed, 8 times in a row |
| `npm run build --prefix web` | 439 files checked, 0 errors, 0 warnings |
| `npm test --prefix web` | 68 passed |
| `npm run e2e --prefix web`, with the published exe | audio 8, media 11, admin 9, onboarding 12 and remote view 22: 62 passed |
| `scripts/publish.ps1` | `Earshot.exe` of 66.8 MB, smoke test passed, the dry run lists 7 steps and changes nothing |
| `scripts/check-forbidden-words.ps1` | passed |

- A test that failed now and then led to a real problem that was there before: two threads that save their first image at once can break each
  other, so an icon could be missing in the window picker (`ImageEncoding`).
- Not done: signing the exe (it needs a certificate), and the direct download (it needs a release).
- Not run for real: the download of FFmpeg, the driver with `-i -h`, the copy to `%LOCALAPPDATA%` and the shortcut, the lock of Windows with the
  view open, and the connection that Tailscale reports. They run against fakes or pretended messages, and are in TESTING.md.

## M9. Zero friction, after the first real installation: DONE

Davinson installed it for real. Everything worked up to *Remote access* (Serve had to be enabled in a page of Tailscale), and the
phone page showed a code with `localhost`, which the phone could not open. Now there is one *Continue*, a box that says exactly what
to do, Serve waits for its page by itself, and no code appears until the PC can be reached. Details in DECISIONS.md.

| Command | Result |
|---|---|
| `dotnet test host/Earshot.sln` | 417 passed, 0 failed |
| `npm run build --prefix web` | 441 files checked, 0 errors, 0 warnings |
| `npm test --prefix web` | 75 passed |
| `npm run e2e --prefix web`, with the published exe | admin, onboarding, audio and media: 43 passed. Remote view not run (unchanged, and it moves the mouse while Davinson uses the PC) |
| `scripts/publish.ps1` | `Earshot.exe` of 66.8 MB, smoke test passed, nothing changed |
| `scripts/check-forbidden-words.ps1` | passed |

## M10. After the first days of real use: DONE

Davinson used it for real: the sound took 4–5 s to follow a pause, play did not work from the lock screen after a pause there, the picture
of the remote view came late, and the status showed codec names. Details in DECISIONS.md.

| Command | Result |
|---|---|
| `dotnet test host/Earshot.sln` | 425 passed, 0 failed |
| `npm run build --prefix web` | 442 files checked, 0 errors, 0 warnings |
| `npm test --prefix web` | 79 passed |
| `npm run e2e --prefix web`, with the published exe | admin, onboarding, audio and media: 45 passed |
| `npx playwright test remote.spec.ts`, only the tests that do not touch the mouse | 5 passed, 22 frames per second. The other 14 were not run: Davinson was using the PC |
| `scripts/publish.ps1` | `Earshot.exe` of 66.8 MB, smoke test passed, nothing changed |
| `scripts/check-forbidden-words.ps1` | passed |

Buffer measured in the tests, which is also the delay: Maximum 1.6–1.8 s (was 3.4), High 1.3 s and Saver 1.1 s (were 2.1).

## M13. Playlists and search from the phone, and updates by themselves: DONE

The phone shows the lists of the player and searches in it, with play, like and queue on every song, if the player has an extension
that speaks the library part of the bridge. The installed copy updates itself from signed releases. Details in DECISIONS.md.

| Command | Result |
|---|---|
| `dotnet test host/Earshot.sln` | 492 passed, 0 failed |
| `npm run build --prefix web` | 447 files checked, 0 errors, 0 warnings |
| `npm test --prefix web` | 80 passed |
| e2e one suite at a time | library 8, admin 12, onboarding 13, audio 9, media 12: all passed. Remote not run (it uses the mouse) |
| `scripts/release.ps1 -DryRun` | `Earshot.exe` 0.2.0 of 66.8 MB, smoke test passed, signed, and the signature checked against `ReleaseKeys.cs` |
| Installed copy | Replaced with 0.2.0 by hand; the panel shows the updater on, and up to date while no release is public |
| `scripts/check-forbidden-words.ps1` | passed |

## M14. Ready to publish: a cleaner phone: DONE

No menus of the browser on long presses, a menu of the song on long press (add to a playlist, queue, like), a bar with what sounds in
the library, High quality by default, no volume slider, settings behind a gear, a status label colored as a whole, and new type.
Details in DECISIONS.md.

| Command | Result |
|---|---|
| `dotnet test host/Earshot.sln` | 495 passed, 0 failed |
| `npm run build --prefix web` | 452 files checked, 0 errors, 0 warnings |
| `npm test --prefix web` | 79 passed |
| e2e one suite at a time | library 12, media 12, onboarding 13, admin 12, audio 9: all passed (one audio test failed once under load and passed twice alone). Remote not run |
| `scripts/check-forbidden-words.ps1` | passed |

## Para Davinson

### Novedades (2026-12-12)
- Mantener pulsada una canción (en la pantalla principal o en una lista) abre su menú: **añadir a una playlist**, poner en cola, me gusta.
- En Playlists y Buscar, abajo sale **lo que suena**; tocándolo vuelves al reproductor.
- Calidad **Alta** siempre por defecto, sin barra de volumen, ajustes detrás de la **rueda** (arriba a la izquierda), el estado de
  arriba a la derecha cambia de color entero, y letra nueva (Jost para los títulos).
- Lo de «añadir a una playlist» necesita la extensión nueva del reproductor (ver notas personales).

### Novedades (2026-12-08)
- **Playlists y Buscar** en la pantalla principal del móvil. Tocar una playlist la abre (no suena): **Reproducir todo** y sus
  canciones. En cada canción: tocarla la reproduce, el corazón la guarda en Me gusta, y el botón de al lado la pone en cola.
  Necesita la extensión propia de tu reproductor: cómo activarla en `local/PERSONAL-NOTES.md`.
- **Actualizaciones solas**: la copia instalada busca versiones nuevas cada 6 horas y solo instala las firmadas con tu clave,
  cuando nadie escucha. **Guarda una copia de `local/release-key.pem`** (ver notas personales). Funciona cuando el repo sea público
  y publiques con `scripts
elease.ps1`.

### Versión elegida: Tailscale (2026-12-07)
La prueba con WebRTC (sin Tailscale) funcionó con wifi, pero con datos necesita un relé TURN de pago a partir de cierto uso. Te quedas con
Tailscale. Todo el trabajo de WebRTC está en la rama `webrtc`, con `WEBRTC-RESUME.md` para retomarlo. Lo que había instalado y desplegado
para probarlo se ha quitado.

### Antes de nada: la fase S no estaba hecha
El objetivo decía que sí, pero en la carpeta solo estaba CONTEXT.md y faltaban FFmpeg, Tailscale y el cable de audio. He hecho todo lo que no toca
el sistema. Lo que queda necesita que estés delante (permisos, un driver, iniciar sesión):

1. Abre `artifacts\publish\Earshot.exe`, pulsa **Continuar** y haz lo que diga el recuadro. Reinicia si lo pide el driver.
   (`scripts\setup-dev.ps1` ya no hace falta para usarlo; instala el FFmpeg más nuevo, que no es el de los tests.)
2. Después de instalar el cable, mira que la salida **y el micrófono** predeterminados sean los tuyos (Windows a veces los cambia).
3. En el móvil: sigue la página «Conectar un móvil» (un código para Tailscale, otro para Earshot) y pulsa **Instalar**.
4. Activa la integración de tu reproductor y comprueba que llegan los datos: ver notas personales (`local/PERSONAL-NOTES.md`).
5. **Guarda una copia privada de `CONTEXT.md` y de `local/`**: no están en git.

### Qué probar a mano
La lista completa está en [docs/TESTING.md](docs/TESTING.md). Lo que más me interesa que confirmes, porque no se puede probar sin ti:

- Que la música sigue el cambio de salida **mientras suena**, y que los altavoces vuelven al dejar de escuchar.
- De wifi a datos con la **pantalla apagada**, y una hora seguida sin cortes.
- En pausa 10 minutos con la pantalla apagada: ¿siguen los controles en la pantalla de bloqueo?
- El **me gusta** con tu reproductor real. La integración está leída y cubre todo, pero nadie la ha ejecutado.
- La vista remota con la pantalla del portátil apagada, y con el monitor 4K a otro escalado.
- Que **Continuar** llega hasta el final: el acceso remoto sigue solo al activar Serve, y el arranque desde su carpeta tras reiniciar.
- Pausar y reanudar **desde la pantalla de bloqueo** varias veces, y cuánto tarda la música en volver.
- La vista remota con datos móviles en *Alta* y en *Ahorro*: si la imagen llega antes que en la versión anterior.

### Bloqueado
| Qué | Por qué | Qué hace falta |
|---|---|---|
| Fase S: instalar FFmpeg, Tailscale y el cable, y activar la integración | Permisos, driver y sesión | Los pasos de arriba |
| Captura real por el cable, cambio real de salida y `tailscale serve` real | No hay cable ni Tailscale, y en la sesión desatendida no se cambia el sistema | Probarlo después de instalar. La captura real en loopback sí está comprobada |
| Instalador de una línea (`irm ... \| iex`) | Necesita una release publicada y el repositorio público | Subir el repositorio y crear una release con `Earshot.exe` y `Earshot.exe.sha256` |
| Firmar el `.exe` | Necesita un certificado a nombre de alguien | Decidirlo antes de publicar. Hasta entonces, Windows avisa la primera vez |
| Capturas del README | Mejor con tu música y tu móvil | Cuatro imágenes en `docs/images` |

### Decisiones que deberías saber
- **Repositorio de GitHub:** me lo pediste tú, aunque las reglas del otro chat decían no crear remotos. Existe `davidxx04/earshot`, **privado**. Subido el
  2026-11-30 porque lo pediste; lo que cambie después se sube cuando lo pidas. Los commits llevan el correo de tu configuración global de git.
- **¿Quitar Tailscale?** Se puede (un solo código y sin cuenta), pero hacen falta servidores que alguien mantenga. Mejor decidirlo antes de publicar.
- **FFmpeg para los tests:** un binario que viene dentro de un paquete npm, en `local/tools` (ignorado). Es la misma versión que descarga ahora el asistente.
- **Si estabas en el PC esta noche:** las ventanas de prueba que aparecían encima eran los tests de la vista remota. Vi en una traza que alguien las apartaba;
  a partir de ahí esperé a que el PC estuviera inactivo. Perdona si te robaron el foco. No uses el ratón mientras corren.
- El audio va por Media Source Extensions y no por `<audio src>` directo: con silencio, Chrome se quedaba parado. Está medido en DECISIONS.md.

### Siguientes pasos posibles
1. Los pasos de instalación y la lista de TESTING.md.
2. Capturas, hacer público el repositorio y crear la primera release.
3. Si la integración de tu reproductor falla con el me gusta, hacer la extensión propia (ver notas personales).
