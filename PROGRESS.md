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
