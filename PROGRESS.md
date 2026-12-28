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

## M15–M16. A design of its own, English only, help for Tailscale, keyboard by itself: DONE

Anybody for all the text (wide thin titles, light text), the cover back at the top with its gradient, roomier round controls; all texts
in English; a *How to fix it* help about Tailscale that works without the PC; the phone keyboard comes up by itself when a tap lands
in a text field of the remote view. Details in DECISIONS.md.

| Command | Result |
|---|---|
| `dotnet test host/Earshot.sln` | 507 passed, 0 failed |
| `npm run build --prefix web` | 454 files checked, 0 errors, 0 warnings |
| `npm test --prefix web` | 81 passed |
| e2e one suite at a time | library 12, media 12, onboarding 13, admin 13, audio 9, remote 23: all passed |
| `scripts/check-forbidden-words.ps1` | passed |

## M17. Keyboard button back, long titles slide, open the player from the phone: DONE

The automatic keyboard did not work in Chromium apps and terminals, so the keyboard button is back and the Backspace key of the bar
is gone. The song title is heavier (250). Long titles and credits slide on the GPU. With nothing open on the PC, the phone offers to
open the media apps that played there. Details in DECISIONS.md.

| Command | Result |
|---|---|
| `dotnet test host/Earshot.sln` | 521 passed, 0 failed |
| Installed on this PC | the two ids of the player became one *Open …*, and the browser of the tests is gone |
| Installed on this PC | the player that plays was remembered with its own exe and name (its id in Windows says neither) |
| `npm run build --prefix web` | 455 files checked, 0 errors, 0 warnings |
| `npm test --prefix web` | 81 passed |
| e2e one suite at a time | media 14, library 12, admin 13, onboarding 13: all passed. Remote not run (the PC was in use; it moves the mouse) |
| `scripts/check-forbidden-words.ps1` | passed |

## M18. New logo, heavier title, cleaner Open list, branches: DONE

The logo of the author, traced into one SVG, is now the icon of the app, the program and the tray, and the mark inside the app.
The song title is heavier (330). *Open …* lists each app once and never a browser or a console program. `main` holds finished
work and versions; `dev` the work in progress. Details in DECISIONS.md.

| Command | Result |
|---|---|
| `dotnet test host/Earshot.sln` | 521 passed, 0 failed |
| Installed on this PC | the two ids of the player became one *Open …*, and the browser of the tests is gone |
| `npm run build --prefix web` | 454 files checked, 0 errors, 0 warnings |
| `npm test --prefix web` | 81 passed |
| e2e one suite at a time | media 14, library 12, admin 13, onboarding 13, remote 23 (the keyboard of M17 included), audio 9: all passed |
| `scripts/check-forbidden-words.ps1` | passed |

## M19. Colors of the logo, the panel as an installer: DONE (on `dev`)

No brown left: neutral by default, near-white buttons and light blue for what is on. The pages draw the logo without its tile.
The panel of the PC is an installer window with three tabs on top and *Next* at the bottom; the overview holds the phones and
opens the settings, and the log page is gone. The tray opens the panel in a window of its own, which it fills. A landing
page in `site/` says what Earshot does, with an opening animation, and links the download. A security review closed what it
found (the panel opens with a one-time code; nothing from the internet comes through Tailscale; safer updates, pairing and
installers). Details in DECISIONS.md and SECURITY.md.

| Command | Result |
|---|---|
| `npm run build --prefix web` | 455 files checked, 0 errors, 0 warnings |
| `npm test --prefix web` | 81 passed |
| `dotnet test host/Earshot.sln` | 562 passed |
| e2e one suite at a time | admin 12, onboarding 13, media 14, library 12: all passed. The remote suite was not run: it moves the mouse |
| `scripts/check-forbidden-words.ps1` | passed |

## After M19

- v0.3.0 (2026-12-16): the repository went public, with the landing page on GitHub Pages.
- v0.3.1 (2026-12-17): queueing songs quickly shows a message for each one.
- v0.3.2 (2026-12-27): the remote view shows maximized windows that draw past their frame, and still
  windows whose first frame was skipped (new tests: `WindowAreaTests`).
- v0.3.3 (2026-12-28): the window of the panel has the sharp icon of Earshot in the taskbar (new tests:
  `PanelTaskbarTests`), and the two codes to connect a phone look different and are both in view.
- v0.4.0 (2026-12-29): the Spicetify extension (M20).

## M20. The Spicetify extension, installed from the panel: DONE

The extension that gives the phone likes, playlists and search is public in its own repository,
[davidxx04/earshot-spicetify](https://github.com/davidxx04/earshot-spicetify) (release 1.0.0, signed with Earshot's key, with
the topic of the Spicetify Marketplace). When Spicetify is on the PC, the overview of the panel installs it with one button.
The phone suggests it, with a link, until it is installed. Spicetify may now be named. Details in DECISIONS.md.

| Command | Result |
|---|---|
| `dotnet test host/Earshot.sln` | 582 passed, 0 failed |
| The installer against the real release 1.0.0 (a temporary test, with fake commands and a temporary folder) | downloaded, signature accepted, written; then `config` and `apply` asked for |
| `npm run build --prefix web` | 455 files checked, 0 errors, 0 warnings |
| `npm test --prefix web` | 81 passed |
| e2e one suite at a time | admin 14, library 12, onboarding 13, audio 9: all passed. media 14 passed twice; in a third run one test failed and passed again on its own run. Remote not run (it moves the mouse) |
| `scripts/check-forbidden-words.ps1` | passed (6 words) |

## Next

See [CLAUDE-NEXT.md](CLAUDE-NEXT.md).
