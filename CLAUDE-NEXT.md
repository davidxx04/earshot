# Next steps

State on 2026-12-29: `main` = `dev`, every test passed, the repo is public, the landing page is live, v0.4.0 is out and the
Spicetify extension is public. Read [CLAUDE-CONTEXT.md](CLAUDE-CONTEXT.md) first. Do these in order; ask the owner before any step that publishes or changes the owner's PC.

## 1. Check v0.4.0 on the PC and the phone

v0.4.0 (published 2026-12-29) adds the Spicetify extension: its own repository, the **Install** button in the overview of the
panel, and the line on the phone that suggests it. It also carries the remote view fix of v0.3.2 (a maximized window that draws
one pixel past its frame, the owner's player, never showed a picture). Installed copies update by themselves within a few hours
when nobody is listening; on a new PC the one-line installer gets it.

1. Check the installed version in the PC panel (or the `version` of `/api/status`).
2. **[TÚ]** In the panel, *Spicetify extension* must say *Installed* or *Connected* (the owner already had an older copy on);
   pressing **Install** anyway replaces it with release 1.0.0 and restarts the player.
3. **[TÚ]** On the phone: Playlists and Search are there, and the line "Using Spicetify?…" is not.
4. **[TÚ]** Open the remote view of the maximized player: the picture must show. If it does not, read the log in
   `%LOCALAPPDATA%\Earshot\logs` ("No picture from the window yet" means the capture still waits for a frame).
5. Check that the Spicetify Marketplace lists **Earshot** (it finds public repositories by their topic; it may take a while).

## 2. Finish the LinkedIn video

The video lives outside the repo, in the owner's folder `video-earshot` (on the old PC: the Desktop; the owner copies it to the new one).

| File | What |
|---|---|
| `20261222-1959-28.5620331.mp4` | PC screen recording, 1918×1022, 30 fps, no sound |
| `movil.mp4` | Phone screen recording, 480×1096, about 24 fps. It runs 2.7 s ahead of the PC one (PC time = phone time − 2.7) |
| `earshot.mp4` | Current cut, 27 s: dead time removed, five captions, ends at the window picker, then an end card |
| `earshot-sin-cierre.mp4` | The same 23 s without the end card, to add more at the end |
| `montaje/` | `build.py` (cuts in phone time, layout, blur of window titles, music), `art.mjs` (renders captions, frame and end card with Playwright), `layout.json` (positions and caption texts), `art/`, `music/ode.wav` |

- Layout: 1920×1080, background #0b0c0e, PC at the left (1198×638), phone at the right (cropped without its status and
  navigation bars), captions bottom left in the landing fonts.
- Music: "European continental anthem", United States Navy Band, public domain, from Wikimedia Commons. It starts at
  88.25 s so its last chord ends with the end card. Keep that when the length changes (`MUSIC_START` / `MUSIC_END`).
- The window picker shows window titles: `build.py` blurs them. Blur anything private in new footage too.
- The video shows the logos of the owner's apps: fine for LinkedIn, but never commit it or put it in the README or the site.

The owner may record one more clip: the remote view working, opening a browser with a music web player and playing a song
there, then the desktop player, so the window opening on the PC shows. When it comes:

1. Find the offset between the PC and phone recordings from an event seen in both (a play or pause).
2. Pick the useful moments and cut every wait (loading, slow taps). The whole video stays at about 30 s.
3. Add the segments after the window picker in `build.py` (caption 5, "Remote view"), blur private titles, rebuild with
   `python montaje/build.py` (FFmpeg from `EARSHOT_FFMPEG`, Earshot's own copy or PATH), check frames from the result.
4. If the captions change, edit `layout.json` and run `node art.mjs "<layout.json contents>"` with `EARSHOT_REPO` set to the clone.

### Then, on the landing page

The owner wants the final video on the landing page too, for example right below the main card (asked on 2026-12-27). Before
adding it, settle with the owner the logos and the music: the rule above keeps the owner's apps out of the site, so it needs
a cut without them (blurred or recorded with a neutral player) and music that can be published, or the owner's OK to change the rule.

## 3. LinkedIn post

Write it with the owner once the video is final: what Earshot does, why the owner built it, the stack (.NET 10, Svelte 5, Tailscale,
WebCodecs, H.264, WebNowPlaying, the Spicetify extension), the website and the repository link. Ask the owner the language and the tone.

## 4. Open decisions (ask the owner)

- **Sign `Earshot.exe`** so Windows stops warning the first time. It costs money: look up the current options and prices,
  explain them, and wait.
- **Restart by itself after a crash.** One crash in weeks of logs (2026-12-14: an access violation in a WinRT finalizer while
  tests ran next to it; the dump had no heap). Proposal not approved yet.
- The manual checks in `docs/TESTING.md`.
