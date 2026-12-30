# Next steps

State on 2026-12-30: `main` is one commit ahead of `dev` (the video of the landing page), every test passed, the repo is public, the landing page is live with its video, v0.4.0 is out
and the Spicetify extension is public. The medium video is on LinkedIn. Read [CLAUDE-CONTEXT.md](CLAUDE-CONTEXT.md) first. Do these in order; ask the owner before any step that publishes or changes the owner's PC.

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

## 2. The videos (done; how to make them again)

They live in `local/Video/` (outside git), with the two recordings and `montaje/`:

| File | What |
|---|---|
| `earshot-medio.mp4` | The one on LinkedIn |
| `earshot-corto.mp4`, `earshot-vertical.mp4` | The short one, wide and for phones. Without sound and smaller, they are `site/video/` |
| `montaje/build.py` | Cuts, sound, blurs and captions; its first lines say how to run it. `layout.json` has places and texts |

- Blur anything private in new footage (`private.py` and `private` in `layout.json`). Look at the result frame by frame.
- `site/film.js` has the places of the phone in each cut and the seconds of each text: change them when the video changes.
- The video on the site is the one exception to the rule about brands: see `docs/DECISIONS.md`.

## 3. Open decisions (ask the owner)

- **Sign `Earshot.exe`** so Windows stops warning the first time. It costs money: look up the current options and prices,
  explain them, and wait.
- **Restart by itself after a crash.** One crash in weeks of logs (2026-12-14: an access violation in a WinRT finalizer while
  tests ran next to it; the dump had no heap). Proposal not approved yet.
- The manual checks in `docs/TESTING.md`.
