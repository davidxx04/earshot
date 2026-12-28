# Earshot

Hear your PC from your phone: a Windows host (C# / .NET 10) that streams the PC audio, controls the media player and opens
a remote view of one window, plus a PWA (Svelte 5 + TypeScript) served by the host.

New session or new PC: read [CLAUDE-CONTEXT.md](CLAUDE-CONTEXT.md) (the whole project, private files, how to work with
the owner), then [CLAUDE-NEXT.md](CLAUDE-NEXT.md) (exactly what to do next).

## Commands

| What | How |
|---|---|
| Set up a new PC | `scripts/setup-dev.ps1` (run it if any tool is missing; `-CheckOnly` only reports) |
| Build everything | `scripts/build.ps1` |
| .NET tests | `dotnet test host/Earshot.sln` |
| Web unit tests | `npm test --prefix web` |
| Web type check + build | `npm run build --prefix web` |
| End to end tests | `npm run e2e --prefix web` (builds must exist; starts the host in safe mode) |
| Run in development | `scripts/dev.ps1` (isolated data folder, fake media source, nothing on the system changes) |
| Single exe | `scripts/publish.ps1` |
| Before every commit | `scripts/check-forbidden-words.ps1` |

If `dotnet` on PATH has no .NET 10 SDK, the scripts look for it in `%ProgramFiles%\dotnet`. FFmpeg is found through
`EARSHOT_FFMPEG`, the config, PATH or the winget links folder.

## Rules

- **Never mention brands of music services or players** anywhere: code, comments, docs, test data, file names, commit
  messages. Say "media app", "player", "source app". `scripts/check-forbidden-words.ps1` enforces it (install the hooks
  with `-InstallHooks`). Spicetify, the open source tool the Earshot extension plugs into, may be named (since 0.4.0).
- Everything in English: code, comments, docs and UI texts (`web/src/lib/i18n.ts`, `web/src/admin/texts.ts`).
- Simple, readable code. Pure logic goes in `Earshot.Core` (no Windows APIs) with tests.
- Tests never touch the real system: no default audio device changes, no `Run` key, no Tailscale routes, no commands to
  real media sessions, no input outside the test window, and the player bridge never uses port 8974. Use `--safe` when
  starting the host by hand.
- Record design decisions in `docs/DECISIONS.md`.

## Branches

- `main`: finished work only. Versions (`vX.Y.Z` tags and their GitHub releases) are made from it with `scripts/release.ps1`.
- `dev`: work in progress. Merge into `main` when it is done and every test passes.

## Map

- `host/src/Earshot.Core`: pure logic (state machines, protocol parsing, coordinates, auth, config).
- `host/src/Earshot.Host`: Windows and web server code.
- `host/tests`: xUnit tests plus two helper apps (a test window and a test player).
- `web`: the phone PWA (`src/app`) and the admin panel (`src/admin`).
- `docs/HOW-IT-WORKS.md`: start here to understand the data flow.
