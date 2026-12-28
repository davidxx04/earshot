# Context for Claude

Read this file first in a new session or on a new PC, then [CLAUDE-NEXT.md](CLAUDE-NEXT.md) for the exact next work.
[CLAUDE.md](CLAUDE.md) has the commands and the repo rules.

## What Earshot is

A free, open source (MIT) program that lets you hear your Windows PC on your Android phone from anywhere, control the media
player of the PC and, when you ask for it, see and use one window of the PC from the phone. The owner built it for their own use
(music on the laptop at home, listened to on the street with mobile data) and as a portfolio piece.

| Part | What it does |
|---|---|
| Host (`host/`, C# / .NET 10) | One self-contained `Earshot.exe`: tray icon, web server on 127.0.0.1, audio capture, encoders, player control, remote view, installer assistant, signed auto-updates, an MCP server (`Earshot.exe mcp`) |
| Phone app (`web/src/app`, Svelte 5 + TypeScript) | A PWA served by the host: now playing with cover, controls, like, playlists, search, quality, remote view with gestures and keyboard |
| PC panel (`web/src/admin`) | An installer-like window with tabs (This PC, Your phone, Overview): setup steps, pairing QR and code, paired phones, settings |
| Landing page (`site/`) | https://davidxx04.github.io/earshot/ on GitHub Pages; `.github/workflows/site.yml` deploys it on a push to `main` that touches `site/` |

How the pieces talk:

- **Network:** Tailscale on the PC and the phone; `tailscale serve` gives HTTPS inside the tailnet and proxies to the public
  port 47821. Never Funnel. The admin port 47822 and the player bridge 8974 listen only on 127.0.0.1 and are never exposed.
- **Audio:** every app plays into a virtual audio cable (the host makes it the default output while a phone listens and puts
  the old one back after); WASAPI capture, one FFmpeg per quality (lossless, high, saver), fragmented MP4 over HTTP, Media
  Source Extensions on the phone. Loopback of the default output when there is no cable.
- **Player control:** the player bridge (a WebSocket server speaking the WebNowPlaying protocol, `docs/PLAYER-BRIDGE.md`)
  wins when a player is connected; the Windows media controls are the fallback. The library part of the bridge
  (LIBRARY_ASK / LIBRARY_RESULT) gives playlists, search, queue and like on any song.
- **The Earshot extension for Spicetify** speaks all of the bridge, library included. It lives in its own public repository,
  [davidxx04/earshot-spicetify](https://github.com/davidxx04/earshot-spicetify) (see below). When Spicetify is on the PC, the
  overview of the panel installs it with one button (`PlayerExtensionInstaller`), and the phone suggests it until it is there.
- **Remote view:** Windows.Graphics.Capture of one window, H.264 (hardware encoder probed first), WebSocket, WebCodecs on the
  phone; taps and keys go back through SendInput, limited to that window.
- **Security:** device tokens from pairing (QR or 6-digit code), checks on every endpoint, a one-time code to open the panel.
  `docs/SECURITY.md`.
- **Updates:** the installed copy checks the GitHub releases and only installs an exe signed with the private key
  `local/release-key.pem`; the public key is in `host/src/Earshot.Core/Update/ReleaseKeys.cs`.

## Documents

| File | What it holds |
|---|---|
| `docs/HOW-IT-WORKS.md` | Start here: each piece and the data flow, in plain words |
| `docs/ARCHITECTURE.md` | Projects, classes, ports |
| `docs/DECISIONS.md` | Every design decision by milestone (M0–M20 and the fixes after), with the rejected option and why |
| `PROGRESS.md` | Each milestone with the commands run and their results |
| `docs/TESTING.md` | What tests cover and the manual checks with a real phone |
| `docs/SECURITY.md`, `docs/PLAYER-BRIDGE.md` | Security model; the bridge protocol and its library extension |

## Private files (git-ignored, never published)

| Path | What |
|---|---|
| `CONTEXT.md` | The original specification, in Spanish. It names the owner's real apps, so it stays private |
| `.forbidden-words` | The brand names that `scripts/check-forbidden-words.ps1` blocks. Without it the check passes silently |
| `local/release-key.pem` | Signs releases. Never commit it, never make a new one: installed copies trust only the current public key |
| `local/player-extension/earshot.js` | An old copy of the extension, from before it was public. The repository of the extension is the one that counts |
| `local/PERSONAL-NOTES.md`, `local/setup-personal.ps1` | How the owner's player is set up, and how to redo or undo it |
| `local/logo-source.png`, `local/tools/` | The source picture of the logo; an FFmpeg from npm used before FFmpeg was installed |

On a new PC the owner copies these into the root of the clone. Check with
`Test-Path CONTEXT.md, .forbidden-words, local/release-key.pem`. If one is missing, ask for it before committing or releasing.

## Setting up a new PC

1. Clone outside OneDrive: `gh repo clone davidxx04/earshot`, then `git checkout dev`.
2. Copy the private files above.
3. `scripts/setup-dev.ps1` (installs what is missing: .NET 10 SDK, Node, Git, FFmpeg, Tailscale, the audio cable). The owner
   must be there: it shows Windows prompts and a driver window.
4. `scripts/check-forbidden-words.ps1 -InstallHooks`.
5. `npm ci --prefix web`, then `scripts/build.ps1 -Test`.
6. To use Earshot on that PC: run the one-line installer from the README (or `artifacts\publish\Earshot.exe`), follow the
   panel, pair the phone again, and install the Spicetify extension from the overview of the panel.

## Working with the owner

- Talk to the owner in Spanish, short and direct. Mark what the owner has to do by hand with **[TÚ]**. No time estimates.
- Everything in the repo stays in English and never names music services or players (CLAUDE.md). Spicetify may be named
  since 0.4.0, as text only.
- Commit, push, release, publish and system changes only when the owner asks. Anything that costs money: explain it and wait.
- Never credit Claude in commits or pull requests: no `Co-Authored-By`, no "Generated with" line. The owner is the only author.
- Keep the name of the owner's PC and tailnet out of anything public.
- Replacing the installed copy: first `GET http://127.0.0.1:47822/api/status` with `Authorization: Bearer <%APPDATA%\Earshot\admin-token>`
  and go on only with 0 listeners and the remote view closed. Then stop `%LOCALAPPDATA%\Earshot\Earshot.exe`, copy
  `artifacts\publish\Earshot.exe` over it and start it.
- The e2e suites run one at a time. The remote view suite moves the mouse: only when the owner says the PC is free.
- Settled on purpose, do not reopen: the owner's email stays in the commits; the `webrtc` branch stays (a parked peer-to-peer version
  that needed a paid relay on mobile data, with `WEBRTC-RESUME.md`; parts may come back); the remote view lists every window,
  consoles and Explorer included; someone holding the owner's unlocked phone is out of scope.
- After the owner's player updates itself, Spicetify needs `spicetify update` first, and `spicetify backup apply` only if that
  fails.

## Branches, versions, releases

- `dev` = work in progress; `main` = finished work and releases. Work on `dev`, run the tests, merge into `main`, push both.
- The version is `<Version>` in `host/Directory.Build.props`. `scripts/release.ps1` (on a pushed `main`, needs `gh` signed
  in and the private key) builds, signs and publishes `vX.Y.Z`; `-DryRun` builds and checks without publishing.
- Published: v0.3.0 (2026-12-16, the repo went public), v0.3.1 (2026-12-17), v0.3.2 (2026-12-27), v0.3.3 (2026-12-28), v0.4.0 (2026-12-29).

## The extension repository

`davidxx04/earshot-spicetify` (MIT; cloned next to this one as `earshot-spicetify`): `earshot.js`, `manifest.json` (the
Spicetify Marketplace lists public repositories with this file and the topic `spicetify-extensions`, and serves `main` from the
default branch), `README.md` (its `#install` section is the link of the phone and the panel), `preview.png`.

- It names the player and calls internal APIs of the player, so it never goes into this repository.
- A new version: change `earshot.js` and its `VERSION` line, commit and push to `main` (the Marketplace takes it from there), then
  sign the same file and publish it, because the panel only installs a signed release:
  `dotnet run --project host/tools/Earshot.Release -c Release -- sign <earshot.js> local/release-key.pem`, then
  `gh release create vX.Y.Z earshot.js earshot.js.sig --repo davidxx04/earshot-spicetify`.
- Released: 1.0.0 (2026-12-29).

## Gotchas

- Windows PowerShell 5.1 treats text a native tool writes to stderr as an error under `$ErrorActionPreference = 'Stop'`:
  the scripts wrap such calls (`Invoke-Checked` in `scripts/_common.ps1`).
- If `dotnet` on PATH has no .NET 10 SDK, the scripts use `%ProgramFiles%\dotnet`.
- Tests never touch the real system (CLAUDE.md). Start the host by hand with `--safe`.
- `PlayerBridgeTests.A_message_that_is_too_long_closes_only_that_player` failed once in a full run and never again alone or
  in 8 repeats.
- The PC panel and the phone app share the design: Fraunces for titles, Hanken Grotesk for text, neutral colors, light blue
  only for what is on.
