# Decisions

Each entry: what was decided, what was discarded, and why. Newest milestones at the bottom.

## Setup

### Repository
- **Decision:** an empty private GitHub repository exists as `origin`, and nothing has been pushed to it. The owner asked
  for the repository to be created. Pushing stays a manual step.
- **Discarded:** no remote at all, which was the original working rule.

### FFmpeg during development
- **Finding:** FFmpeg, Tailscale and the virtual audio cable were not installed when development started.
- **Decision:** nothing was installed on the system. Development and tests use an FFmpeg 6.1 binary that comes from an npm
  package kept in the git-ignored `local/` folder, selected through `EARSHOT_FFMPEG`.
- **Discarded:** adding that package to `web/package.json`. It would tie a GPL binary to an MIT project for no benefit,
  because `scripts/setup-dev.ps1` installs FFmpeg properly.

### winget id of Tailscale
- `winget -e` compares ids case-sensitively, so the id used is `Tailscale.Tailscale` (checked with `winget show`).

### Audio cable installer
- The download page lists several packs, so the scripts read the page and take the highest `VBCABLE_Driver_PackNN.zip`. The
  setup program is run elevated only if its Authenticode signature is valid and belongs to its author (checked:
  `CN=BUREL VINCENT Entrepreneur individuel`, status `Valid`).
- **Discarded:** undocumented silent switches. The normal installer window is shown.

## M0 spikes

### 1. Live audio in Chromium: MSE with fragmented MP4
Tested with Playwright Chromium 151 and Chrome 158. One FFmpeg encoder per format, PCM on stdin, shared by all listeners,
20 seconds per case.

| Delivery | Sine | Silence |
|---|---|---|
| Ogg/Opus VBR in `<audio src>` | plays, 3 underruns in 20 s | **never starts** |
| Ogg/Opus CBR in `<audio src>` | plays, 3 underruns | plays, 3 underruns |
| Ogg/FLAC in `<audio src>` | plays, 3 underruns | **never starts** |
| fMP4/Opus through MSE | no underruns | no underruns |
| fMP4/FLAC through MSE | no underruns | one underrun at startup |

- **Decision:** MSE with fMP4 (`audio/mp4; codecs="opus"` and `"flac"`) over a progressive HTTP response read with `fetch`.
- **Why:** Chromium reads progressive media in large blocks. Silence compresses to 2–6 kbps, so a block never fills and
  playback stops, which breaks the "keep the stream alive while paused" requirement. MSE also gives control over the buffer,
  which the 2 s / 3 s target and the jump to live need.
- **Also checked:** joining mid-stream works by sending the `ftyp`+`moov` header and then starting at a `moof`. Changing
  codec with `SourceBuffer.changeType` in `sequence` mode gives one continuous buffer with no gap, so quality changes and
  reconnections reuse the same `<audio>` element.

### 2. Encoders
`ffmpeg -encoders` lists `h264_nvenc`, `h264_qsv`, `h264_mf`, `libx264`, `libopus` and `flac`. The four H.264 encoders open
on the development laptop.

### 3. Window capture
`Windows.Graphics.Capture` works from an unpackaged .NET 10 process: 484×392 frame of a test window, correct center pixel
before and after a color change, borderless capture allowed, **0 frames in one second when nothing changes**.

### 4. H.264 with WebCodecs

| Encoder | First frame | Next frames | WebCodecs (Chrome) |
|---|---|---|---|
| `h264_nvenc` (`-tune ull -zerolatency 1 -delay 0`) | 114–310 ms | 5–6 ms | decodes 12/12 |
| `h264_qsv` (`-async_depth 1`) | 325–645 ms | 6–9 ms | decodes 12/12 |
| `libx264` (`-tune zerolatency`) | 25 ms | 5–6 ms | decodes 12/12 |
| `h264_mf` | **no output after one frame** | – | – |

- **Finding:** `-fflags nobuffer` makes FFmpeg drop the frame it used for probing, so the first frame is lost. Not used.
- **Decision:** FFmpeg writes **FLV**, not raw H.264. FLV tags carry their length, so the host knows a frame is complete
  without waiting for the next one, which matters when the window does not change for minutes. The host converts each tag
  to Annex B before sending it to the phone.
- **Discarded:** raw Annex B from FFmpeg. The end of a frame is only known when the next one starts.
- **Decision:** the encoder probe feeds **one** frame and requires its output within a few seconds. `h264_mf` holds frames
  back, so it is skipped on this machine, and `libx264` is used if no hardware encoder passes.

### 5. Windows media controls
`GlobalSystemMediaTransportControlsSessionManager.RequestAsync()` works from an unpackaged process (read only: sessions were
listed, no command was sent).

## M1 and M2

### The encoder starts with silence
The first listener has no backlog, so its buffer started at 0.4 s. The encoder now receives the length of the target buffer
in silence when it starts. Measured after that: 2.1 s (Opus) and 3.4 s (FLAC), as asked.

### Who is a listener
- **Decision:** a phone with an audio stream open, or with a live WebSocket that says it wants to listen. The WebSocket uses
  protocol pings (every 5 s, 10 s to answer), which the browser answers even if the page is frozen. When it dies, the
  streams of that phone are closed as well.
- **Discarded:** trusting the TCP connection. Behind a local proxy, a dead stream can look open for minutes.

### Slow connections
If a listener falls about 8 s behind, the host closes its stream and the phone connects again from live, instead of dropping
pieces in the middle.

### Play and pause on a protocol that only has a toggle
The bridge remembers what it has just asked for (2 s at most). Otherwise the automatic resume and the phone could both send a
toggle and cancel each other. Found by an end to end test.

### The bridge always wins
While a player is connected to the bridge, the session selector is hidden. A pinned Windows session only applies when there is
no player on the bridge.

### When the system pauses the phone
A call or unplugged headphones pause the `<audio>` element. The player of the PC is paused too, so nothing is missed.

## M3

### Admin token
The settings panel uses a token stored in the data folder of the Windows user, sent as a header and never as a cookie. The tray opens
the panel with the token in the fragment of the address, which is not sent to the server and is removed at once.

### Pairing attempts
Five mistakes kill a code, and ten failed attempts in a minute (code or link) make everybody wait. Correct ones do not count.

### Routes of other programs
If the HTTPS port 443 of Tailscale Serve already leads somewhere else, Earshot uses 8443 or 10000 instead of replacing it, and "Undo setup"
only removes a route that Earshot created.

## M4

### Only the client area is sent
Windows captures the whole window. The host crops it to the client area, so 0–1 coordinates map directly, and the buttons of the
title bar cannot be pressed by mistake. Some windows that draw their own title bar put their content a pixel past the visible frame
once maximized (a player measured 1922×1022 from (-1,-1) inside a frame of 1920×1021). Only the part inside the frame is used, for
the picture and for the taps: before v0.3.2 such a window never showed while nothing in it moved.

### Who sets the pace
The phone acknowledges each picture and at most four are on their way, so on a slow network the frame rate drops instead of the delay growing.
Nothing is sent while the window does not change, except three copies of the last picture right after a change: some hardware
decoders do not show a picture until the next ones arrive.

### Key pictures come from restarting the encoder
The FFmpeg command line cannot be asked for one. A restart takes 100–300 ms, and is limited to two per second.

### Input safety
Before every click: the point must be inside the client area, the window must get the foreground, and the pixel must really belong to it
(`WindowFromPoint`). Otherwise the event is ignored.

### Native menus
Menus that a program draws in a separate window are not captured by Windows with it, so they are not seen in the remote view. Programs that
draw their menus inside their own window (web-based ones) work normally. `Esc` closes a menu that cannot be seen.

### A monitor that is switched off
If Windows still considers it connected, the window is captured normally. If it was disconnected, the window is moved to the main monitor.

### Safe mode and the remote view
`--safe` hides every window from the remote view unless `--remote-only <process>` names one. The tests use it, so they cannot even see
the windows of other programs.

## M5

### One exe
Self-contained, single file, compressed: 66.7 MB, nothing next to it. No trimming, because WinForms, COM and WinRT rely on reflection, and the
risk is not worth the megabytes.

### Order of the assistant
Start with Windows goes before the audio driver, so if the driver asks for a restart, Earshot opens by itself afterwards and
the assistant continues. Each step looks at the real state, so nothing has to be remembered.

### Installing the cable
Windows often makes a new device the default one. The assistant saves the outputs before and puts them back after.

## M6 and M7

### MCP without its own state
`Earshot.exe mcp` asks the running host for everything through the admin API, so there is only one place that knows what is playing.

### Connections that hang
- **Finding (review):** inside a VPN without signal nothing fails. What was open goes silent, and new connections wait for minutes.
- **Decision:** the PC always has something to say (audio all the time, a ping every 4–5 s on the WebSockets), so silence means dead: 6 s for the
  audio, 12 s for the state, 10 s for the remote view. Tested with a proxy that goes silent.

### Errors at the edges
Drivers, COM, WinRT and other programs fail in many ways, so the code that talks to them catches any exception, shows or logs it, and goes on:
the audio hub, the presence actions, the output switch, the media session and the closing of each piece. Everywhere else only the
expected exceptions are caught.

### Stopping by hand
20 s after "Stop listening" the player is paused and the output restored, like after losing the connection, so the music does not jump to the
speakers. The phone that stopped does not show "the connection was lost".

### Updates of the app
The service worker updates by itself, but the page only reloads when nobody is listening and the remote view is closed.

### Not tested automatically
Covers that fail, ports reserved by Windows, the reload after an update and the closing of the remote view at the wrong moment were fixed and
read by hand: provoking them in a test would need more machinery than the fix.

### Frames that do not match
While a window is restored or resized, frames of the old size still arrive. They are skipped (for a second at most), because 0–1 coordinates only make
sense over the whole client area. A skipped frame is kept and read again until a newer one comes: a window that does not change
sends no other, and after that second it is shown as it is.

## M8. Installing without friction

The wish: download one exe, accept what has to be accepted, scan a code, and that is all.

### What was learned from a well known open source game streaming pair
- They also use a virtual output to silence the speakers, and also ask to pair (with a PIN, in a web panel). Away from home they need open ports
  or a VPN, so there is nothing simpler to copy there.
- Low-delay video over UDP is right for games. Here 2–3 s of buffer are wanted, because they are what survives the street.
- Running as a service makes it available before signing in, but then capturing windows does not work, and the audio and the player
  belong to the session anyway. **Decision:** no service. Say clearly what happens after a restart, and when one is pending.

### Two codes instead of one
One code for everything would need the phone to reach the PC without Tailscale: opening a port in the local network, or a public page. The panel
shows the code of Tailscale, notices the phone in `tailscale status`, and changes to the code of the PC. Nothing new is exposed.

### Without Tailscale?
There are ways to connect both directly with one code and no account: by public key (iroh, for example, with a native app) or with WebRTC (which
keeps the web app). Both need servers that somebody has to keep: to find each other, and relays for the networks that do not allow
anything better. Not now: it is a decision to take before publishing widely.

### FFmpeg is downloaded, not installed
- One file in the folder of Earshot: no winget, no prompt, and it goes away with the folder.
- **6.1.1 essentials**, the same build every test runs with (its `-version` says so), with the SHA-256 that winget publishes for that zip. Not
  the newest one on purpose: it only reads what Earshot itself gives it, and what is tested is what is used. An FFmpeg of the
  user is respected.
- It is not inside of the exe: it would double its size, and its license is not ours.
- The address and its size were checked with a HEAD request. The download and the hash are tested against a fake server. The first real
  download will be the one of the first installation.

### The driver without its window
`-i -h` is what people in the forum of its author use; it is not documented. If the cable does not appear, the next attempt shows the window, so
the worst case is the way it was before. Windows always asks whether to trust the driver.

### The program copies itself
Before, Windows would have started it from the downloads folder. Only the content is copied: the mark of a downloaded file would make Windows
ask at every start, and the user has already accepted it. A build from source is never copied.

### Signing
Not done: it needs a certificate in the name of somebody. Until then Windows warns the first time. To look at before publishing.

### The install button
Chrome says that the app can be installed when it wants (at least a tap and some time looking at it). Until then the card explains the menu.

### Relays
- `CurAddr` empty in `tailscale status` means relay. Two looks in a row are needed, 20 s apart, so the quality does not jump at the start.
- The phone is found by `X-Forwarded-For`. It could be invented by a program on the PC, and all it would change is this description.

## After the first real installation

The first real installation stopped at *Remote access*: Tailscale wanted Serve enabled in its page. The panel said so in the list of
steps, but the page to connect a phone was one click away and showed a code with `localhost`, which the phone cannot open. Nothing
said that a step was missing, nor what exactly to do.

- **One button, one box.** *Continue* runs what is missing. What the user has to do is said in one box, above everything, in the
  language of the panel, with the page or the restart one press away. The per step buttons are gone.
- **No code that cannot work.** Without a route in the tailnet, the phone page has no code. The overview says what is missing.
- **Serve without coming back.** Its page opens by itself, and the step waits for it (10 minutes) running the command again. The
  command of Tailscale waits by itself in the versions that do it, and is run again in the ones that end.
- **The certificate first.** Tailscale gets the HTTPS certificate on the first visit. The assistant makes that visit, so the phone
  does not wait for it.
- **Restart now.** The driver may need it. Only when the user presses it, and never in safe mode.
- **The steps are written to the log** (`%LOCALAPPDATA%\Earshot\logs`), so it shows where it stopped.
- Steps 1 to 3 on the phone page, with what to press in the app of Tailscale. The words of its buttons are not copied, because they
  change between versions and languages.

## M10. After the first days of real use

### Less delay in the sound
Pausing and playing took 4–5 s to be heard. The delay was the buffer: 2–3.4 s sent at once to a new listener, fragments of 0.4 s, and
a jump back to live only at 8 s behind, so every stall stayed in the delay.

- **Decision:** 1 s of buffer in Opus and 1.5 s in FLAC, fragments of 0.2 s (headers cost about 4 kbps more), and a jump to live when the
  delay goes 3 s over the target.
- **Pausing on the phone silences it at once.** The `<audio>` element is paused, which also keeps the lock screen in step with it. While
  paused, the position follows live, so playing again starts with the least delay, and the buffer does not grow.
- **Discarded:** keeping the element playing silence while paused, which the stream used to do so that the lock screen controls survived.
  With the element playing and the lock screen saying "paused", play on the lock screen came back to "paused" at once and did not reach
  the PC. A paused element keeps the controls like in any other player.
- **What it costs:** less margin against a bad network. A stall now adds its length to the delay (up to 3 s more), and the next pause
  clears it.
- After a pause here the phone sounds again by itself when the PC plays (from the PC or the remote view), and while the remote view is
  open, so a video started there is heard even with the player paused.

### The picture of the remote view
The taps arrived in 1–2 s, and the picture took longer. The phone acknowledged a picture when it arrived, not when it could decode it, so
a slow phone piled pictures up in its decoder while the PC went on sending. And the PC sent the window at its size, up to 2560 pixels wide,
to a phone that shows it at less than half.

- **Decision:** the phone acknowledges a picture when its decoder takes it (the `dequeue` event of WebCodecs), and at most three are on
  their way instead of four.
- **Decision:** a quality for the picture, chosen in the view: Maximum (2560 wide, 8 Mbps), High (1600, 4 Mbps) and Saver (1280, 1.5 Mbps).
  *Auto* is High on wifi and Saver on mobile data or through a relay. Older versions of the app only said if the network was metered, and
  the host still understands it.
- **Discarded:** acknowledging when the picture is drawn. Some hardware decoders keep a picture until the next ones arrive, and with three on
  their way that could stop everything.

### Names of the qualities
The status showed the codec (FLAC, Opus 192), which says nothing to most people. It now says *Maximum quality*, *High* or *Saver*; the codec
and the kbps are in the sheet that opens when it is tapped. The picture uses the same names.

### Two cables in the list of outputs
The cable installs *CABLE Input* and *CABLE In 16ch*, two entries of the same cable: the second one is for programs that want 16 channels.
They sound the same. Earshot uses *CABLE Input* and only captures two channels. Nothing is hidden: that would mean disabling a device of
Windows.

## M11. Less delay in what you do, and only the app

Tried next to M10 and kept on 2026-12-07.

### Taps and the picture
- **A tap clicks as soon as the finger is lifted.** It used to wait 250 ms in case a second tap came. A quick second tap now
  clicks again on the point of the first one, which Windows takes as a double click, like with a mouse.
- **The SPS says that pictures are never reordered** (`H264Sps`, `bitstream_restriction` with `max_num_reorder_frames = 0`).
  NVENC does not write it, and without it many phone decoders keep several pictures before showing one, so the result of a
  tap waited for later pictures to push it out. Game streaming rewrites the SPS for the same reason.
- The copies of the last picture go out 50 ms after a change instead of 120 ms, for the decoders that still keep pictures.
- Measured on the PC itself, from a change of the window to the canvas: about 40–65 ms. The rest of the delay seen on the phone
  is the network and its decoder.

### Commands are heard sooner
- **The audio buffer starts small** (0.5 s in Opus, 0.8 s in FLAC) and each stall raises it by 0.25 s, up to the old 1 s and
  1.5 s. A good network gets little delay, and a bad one stops stalling.
- **After a command** (next, previous, seek, volume, play, or a tap in the remote view) the phone skips what is buffered beyond
  the target: it was from before the command.

### Only the app
On a phone, the page in the browser only installs the app; the player is used from the home screen. One way of using it,
nothing to choose. The QR link pairs the phone before installing, so the app opens ready. Computers (while developing) and
automated tests still see everything.

### Only one cable
The setup disables *CABLE In 16ch*, so only one cable appears in the outputs of Windows. It can be enabled again from the sound
settings.

At first this used `pnputil /disable-device`, as administrator. It disables the device, but Windows keeps the output in the list as
active, so the step never ended. It now does what the sound settings do (`IPolicyConfig.SetEndpointVisibility`), which needs no
administrator and no prompt.

## After the first real tests

### Quiet audio is raised
The phone got the volume of the player, which was at half: on the PC the speakers made up for it, and the phone at its loudest
was still quiet. Earshot cannot set the volume of every player, so it raises the audio itself (`AutoLevel`, before the encoders).
- The gain follows the loudest recent peaks: down at once when a sample would pass the top, up at 1.5 dB per second after 4 seconds
  with no peak near the top. So it settles where the player would be at full volume, and the music keeps its own ups and downs.
- At most +18 dB, and never below 1: audio that already reaches the top passes as it is, also in lossless.
- It starts high, and the first loud sample brings it down, so the start is not quiet. A setting in the panel turns it off.
- **Discarded:** a normalizer like FFmpeg's `loudnorm` or `dynaudnorm`, which need seconds of audio ahead, and so seconds more of
  delay.

### The port of the player bridge
Two copies of Earshot (the trial next to the installed one) want the same port for the player bridge. The second one tried again
every 30 seconds, and each failed start wrote a long error to the log. It now looks whether the port is free before starting.

## WebRTC instead of Tailscale: tried and parked

Phones connecting straight to the PC over WebRTC, with a Cloudflare Worker to serve the app and introduce them, was built and tried
(M12, branch `webrtc`). On wifi it connected directly in about a second. On mobile data it did not connect: carrier NAT needs a TURN
relay, a server that is free up to a limit and then costs money per GB.

- **Decision (2026-12-07):** stay with Tailscale. It is more comfortable for the owner, and it needs no server of ours.
- The branch keeps all the work, and `WEBRTC-RESUME.md` on it says what was tried, what was turned off and how to pick it up again.

## M13. Playlists and search from the phone, and updates by themselves

### The library comes from the player
The phone shows the lists of the player and searches in it. The player is asked through the bridge, with an extension of its protocol
(`LIBRARY_ASK` and `LIBRARY_RESULT`, see `PLAYER-BRIDGE.md`), so Earshot needs no account and no key of any service.
- **Discarded:** the official web API of the music service. In developer mode it needs a paid account of the developer, it allows a
  handful of users, and more than that is only granted to companies. A player extension works for everybody who installs it.
- So playlists and search need a player with an extension that speaks this. Without it the two buttons do not appear and everything
  else works as before.

### A list opens, it does not play
Tapping a list shows **Play all** and its songs. Each song has three things: a tap plays it, the heart likes it, and the button next to it
adds it to the queue. A song from a list plays inside that list (what comes next is the rest of the list); a song from a search plays
alone. Playing from here starts listening on the phone without the play toggle, which would have paused it again.
- The heart is optimistic, like the one of the player, and goes back if the player says no.
- Pages of 100 songs while scrolling, search 350 ms after the last key, and only the latest search counts.

### Updates signed by the author
The installed copy updates itself from GitHub releases, but only with an exe signed by the author's private key (ECDSA P-256), with the
version of the release inside. Details in `SECURITY.md`.
- It installs when nobody is listening and the remote view is closed: an update never cuts the music.
- On by default, with a switch in the panel. The button *Check for updates* installs what it finds even with the switch off.
- **Discarded:** only checking the SHA-256 published next to the exe (whoever can publish can change both); a code signing certificate
  (it costs money every year and needs a name, and it can be added later on top of this); a store or winget (registration and review
  for every version).

## M14. Ready to publish: a cleaner phone

### What changed and why
- **No menus of the browser.** A long press on a picture offered to copy it, and on a text to search it. Nothing on the phone app can be
  selected now (except text fields), and the long press is ours.
- **A long press on a song opens its menu**: add to a playlist, queue, like. On the player screen too: the phone asks the player which song
  sounds (`now`), because the bridge only gives its title. The list of playlists only shows the ones that take songs (`editable`).
- **A bar with what sounds** at the bottom of the library; a tap goes back to the player from any depth. Plain colors, no blur: it is
  the cheapest thing that works on a slow phone.
- **High quality always, unless chosen.** *Auto* (lossless on wifi, Opus on mobile data) is gone for the sound: Opus 192 is
  indistinguishable on a phone, uses a quarter of the data and has less delay. Phones that had *Auto* get High. The picture of the remote
  view keeps its *Auto*.
- **No volume slider.** The volume is the phone's own.
- **Settings behind a gear** at the top left: the PC it is connected to, the connection, the quality and the numbers. The status at the
  top right is a label whose whole color is the state (green live, amber on the way, red without connection), instead of a dot.
- **Type.** Titles in Jost, a free geometric font in the line of the 1920s ones (like the paid Cocomat Pro, whose free version is for
  personal use only), and the rest in Sofia Sans with numbers of equal width. The monospaced font for numbers and the middle dot between
  artist and album are gone: they read as a template. Artist and album are joined with a dash.

## M15. A design of its own (trial, partly kept in M16)

### What changed and why
- **Rare, thin type.** Titles in Anybody, wide (140%) and hairline thin (weight 160), from a variable font with width and weight
  axes; labels, credits and numbers in Azeret Mono, small, uppercase and spaced. Both free (OFL) and rarely seen in apps. Jost and
  Sofia Sans leave the phone app.
- **The player is a poster with controls.** Square cover with square corners, the title big under it, and the controls in a band of
  cells split by hairlines (shuffle, previous, play, next, repeat), like the keys of a machine. The main cell is the only filled
  surface. The heart sits by the credits, since it belongs to the song. Playlists, search and remote view in a row of cells below.
- **No rounded cards, gradients, glows or shadows** anywhere on the phone: flat colors that follow the cover, hairlines, square
  pictures and buttons. The progress bar is a hairline with a playhead and the times at its ends.
- The library, the song menu, the settings and the toast follow the same rules.
- If it does not convince, the commit before it is the way back.

## M16. English only, help for Tailscale, a calmer player, a keyboard that comes by itself

### What changed and why
- **English only.** The phone app and the panel drop Spanish (and the choice by the language of the browser): one language to
  write, test and keep right before going public. `t()` stays, so another language can come back as one more dictionary.
- **Help for Tailscale.** When the PC does not answer, it is almost always Tailscale off on one side. The *Can’t reach your PC*
  screen says so and opens *How to fix it*: three steps with two drawings, including **Always-on VPN** on Android so it does not
  turn off by itself. It is part of the app (in the cache of the service worker), because it is needed exactly when the PC cannot
  be reached. When the state socket has been down for 6 s more, the player shows the same question with the same link. The README
  has the same steps.
- **A calmer player** (after the M15 trial): the cover goes back to the very top, full width and fading, but a little shorter
  (48% of the screen) so the title and the controls have room; the gradient of the cover's colors is back behind everything.
  It keeps the wide, thin titles in Anybody, which stays. Controls are round again: previous, a big play or *Listen here*,
  next and the heart in one row; Playlists and Search as two wide pills; shuffle, repeat and *Remote view* under them.
- **One family for all the text.** Azeret Mono (small caps everywhere) looked like a template and read badly; Geologica, tried next,
  was heavier than the hairline titles and looked generic beside them. Now everything is Anybody: titles wide (140%) and hairline
  thin, the rest light (300, buttons 350) and a little wide (112%), the same face the song menu already used. Compared side by side
  with fifteen thin faces (Hubot Sans, Mona Sans, Anek Latin, Unbounded…): only the same family matched the titles.
- **The keyboard comes up by itself in the remote view**, and its button is gone. After every tap the host looks where the focus
  went: the caret, which classic controls, browsers, Chromium apps and most programs have, and UI Automation for controls without a
  caret (WinUI, XAML). Programs built on Chromium are only asked about their caret, because a UI Automation question turns on all of
  their accessibility, which slows them down. Asking only after a tap costs nothing while the view is just watched, and the answer
  arrives while the browser still lets the page bring up the keyboard. If a program says nothing either way, the keyboard does not
  come: then the button would have to come back. (Undone in M17: it did not work in real use.)

## M17. The keyboard button is back, long titles slide, and the phone opens the player

### What changed and why
- **The keyboard button is back**; the keyboard no longer comes by itself. On the phone it did not come up in the apps that matter:
  programs built on Chromium (browsers, many media apps) and terminals have no system caret, and asking them through UI
  Automation turns on all of their accessibility, which slows them down. Making it work everywhere was not worth that, so the
  host no longer looks at the focus after a tap. The **Backspace key of the bar is gone**: the Backspace of the phone keyboard
  already works (the hidden text box keeps a few invisible characters for it to delete). The keys of the bar keep the keyboard
  up.
- **The song title is a little heavier** (Anybody 250 instead of 160): hairline thin was too faint beside the light text.
- **Long lines slide.** A title that does not fit in two lines, or credits that do not fit in one, go on one line that slides to
  its end and back, resting 1.4 s at each end, at 32 px/s. It costs next to nothing: the browser moves it on the GPU (Web
  Animations on `transform`), with no JavaScript and no layout per frame, the line is only measured when its text or its width
  change, it rests while the library or the remote view cover the player, and the browser stops it when the screen is off.
  Only the two lines of the player move. Lists keep their "…": twenty moving rows would be noise, and more for the GPU to do.
  Nothing moves when the phone asks for less motion.
- **The phone opens the player on the PC.** When nothing is open there, the player offers *Open …* for the media apps that have
  played on this PC, the most recent first (three at most). Nothing is searched for and no list of apps is kept in the code:
  when Windows says that an app starts to play, the host remembers it with the exe that is sounding at that moment (from the
  audio sessions of Windows, the loudest if several sound). The id of the media controls is not enough: apps built on Chromium
  use one that says nothing of where they are, with no Start menu entry behind it. Apps changed by a mod open as they are,
  because their own exe is what starts. Store apps are opened with `shell:AppsFolder\<id>`. The phone sends only the id, and only
  an app on that list is opened. A player in a browser tab cannot be opened this way: only its browser. The helper apps of the
  tests play on the same PC, so ids that start with `Earshot.` are never offered.

## M18. A new logo, a heavier title, a cleaner Open list, and branches

### What changed and why
- **A new logo**: three swooshes that curl inwards, from black to silver. The author drew it as a picture; it was traced into
  three paths with a gradient each, so every icon comes from one small SVG (`web/public/icons/icon.svg`) through
  `npm run icons`, as before. The app and program icons keep it as drawn, dark on a white tile, because the swooshes are dark.
  The maskable icon has no corners and a smaller drawing. The tray icon is the drawing alone in one color, which still tells the
  state (gray idle, warm listening, red remote view). Inside the app the mark is the same three paths in the accent color, the
  smaller the fainter, as in the drawing.
- **The song title is heavier again** (330 instead of 250).
- **Open … lists each app once, and only apps worth opening.** Windows gives one app different ids depending on how it was started,
  so the same exe is the same app. A program without windows is not kept (read from its PE header): the browser that runs the tests
  plays too, and opening it showed an empty terminal. Web browsers are not kept either (the ones registered in
  `Clients\StartMenuInternet`): opening one would not bring back the page that played. Old lists are cleaned once when the host
  starts.
- **Branches.** `main` holds finished work, and every version is made from it: `scripts/release.ps1` refuses another branch or a
  commit that GitHub does not have, and tags that commit. Work in progress goes to `dev` and is merged into `main` when done. A
  branch only for versions would repeat what the tags `vX.Y.Z` and their releases already say.

## M19. The colors of the logo, and the panel as an installer

### What changed and why
- **No more brown.** Without a cover (or with a gray one) the app takes the colors of the logo: near black, buttons in a white
  that is a little gray and a little blue, and a light blue only for what is on (a like, shuffle, repeat, the keyboard of the
  remote view, the song that plays in a list) and for focus. With a cover the colors still follow it, as before. The tray icon is
  neutral gray when idle and light blue while somebody listens.
- **The logo without its tile in the pages.** The icons keep the white tile: a launcher needs a solid background, and the dark
  metal reads on it. A white square in the middle of a dark screen looked pasted, so the pages draw the swooshes alone: dark
  metal on the light page of the panel, and on dark screens every gray turned around (black becomes white), which keeps the
  shine. One component (`web/src/lib/Logo.svelte`) makes both from `icon.svg`, so the icons and the pages never differ.
- **The panel of the PC is an installer.** A light page, the color of the tile, holds one dark window, like the installers of
  big programs: three tabs along the top (this PC, your phone, overview, each with a check when done) and at the bottom of each
  page a bar with *Next* on the right. Every button that went on is now *Next*. The overview keeps only what tells the user
  something (audio source, player bridge, Tailscale), lists the phones with a button to remove each, and opens the settings,
  which go back to it. FFmpeg, the video encoder and the start with Windows left it: the steps of this PC already check them,
  and a pending restart of Windows shows as a warning under the title. The *Log* page left too: nobody read it there, and the
  files stay in `%LOCALAPPDATA%\Earshot\logs`.
- **The look** follows the references the author chose: a thin, sharp serif for the few big words (Fraunces at its display
  size), a plain grotesque for the rest (Hanken Grotesk), round buttons, and states as filled blocks (green ready, yellow to do,
  red failed). Both fonts are under the Open Font License, so they can ship in a public repository; the paid fonts of the
  references could not.
- **The panel in a window of its own.** In a tab it looked like a website, and it was not clear that something was installed on
  the PC. In its own window, a light page around a dark window looked like a window inside a window, so the panel now fills
  the window: one bar on top with the name, the three steps and the PC, the page, and the bar with *Next* below. The tray opens it with `--app` (no tabs, no address bar), which browsers built on Chromium understand: the default
  browser if it is one of them, otherwise another one of the PC, otherwise a tab as before. The menu item is *Open Earshot*.
- **The window of the panel is Earshot in the taskbar.** Its icon looked blurred there: browsers give a window of `--app` the
  16 pixel icon of the page and Windows stretches it, and a page that offers bigger icons changes nothing (tried with an SVG
  and with a PNG of 192). So after opening it, the host writes on that window the taskbar properties that Windows has for
  this (`System.AppUserModel`: id, name, icon and command, those of `Earshot.exe`). The taskbar then draws the icon of the
  exe, and pinning the button opens Earshot, not the browser. Setting only the icon of the window (`WM_SETICON`) did not
  change the taskbar. Only a window that was not there before is marked, so another panel or page stays as it was.
- **Two codes that never look the same.** The page to connect a phone showed the code for Tailscale and then the one of Earshot
  in the same place, with the same size and almost the same words, and it goes on by itself while the user looks at the
  phone: it was easy to believe that the second code was the one already scanned. Now both have a card from the start, *Code
  1 of 2* and *Code 2 of 2*. The second one is locked until the phone has Tailscale; then the first one becomes a check without
  a picture, and the code of Earshot opens on the other side, on a light card with the logo in the middle of the code. That
  code is made with the highest error correction, so it is read with the logo over it (checked with a reader: small, blurred
  and tilted). A page in between that says "now scan another one" was rejected: it is one more press with the phone in hand.
- **A landing page** (`site/`): what Earshot does in three lines, two real pictures (the phone and the panel, taken from the
  tests with made-up data; the phone plays *Für Elise*, so the song is known at a glance, with the portrait of Beethoven by
  Joseph Karl Stieler as its cover: both are in the public domain, and only the title and the painting show, no recording) and one button that downloads the latest `Earshot.exe`; the program installs the rest. It opens
  the way the reference the author chose does: on the light page, the words of the title move once to new places, and then a
  dark card with the metal of the logo opens in the middle, grows, and becomes the first screen, where the title rises line by
  line. On a phone the words keep above and below the card. The whole opening takes about three seconds.
  Any wheel, touch or key ends the opening at once; with reduced motion, or without scripts, the page is shown as it ends.
  Further down, lines rise from masks, the lines of the page draw themselves and the picture of the panel opens. Plain HTML
  and CSS in the look of the panel, published with GitHub Pages, which is free for public repositories: the workflow is
  skipped while the repository is private.
- **The video on the landing page** (`site/film.js`, `site/video/`): the real app with the real PC, 31 s in a loop and without
  sound, between the first screen and the page. The phone of the first screen does not leave: it travels to its place in the
  video while the PC comes up beside it, so the page says what Earshot is before any text does. Then the window stays on the
  video, which makes room for three short texts; the line over each one fills while the video shows it, and a click on a text
  goes there. A card that grows, a plain box and a video that moves with the scroll were tried too. The last one needed a
  file ten times bigger and a very long scroll, and the taps looked odd out of time.
  - A phone gets its own cut, with the PC over the phone, and the texts come after it: beside each other they were too small.
  - A big screen that can play it gets 4K (AV1, 8 MB); the others, 1080p (H.264, 3 MB). With reduced motion, or without
    scripts, the video is a box with its controls.
  - The video shows music apps as they are. It is the one exception to the rule about brands, agreed with the author on
    2026-12-30: a demonstration with the real programs, never named in a text, and the page says that Earshot is not
    affiliated with any music service. The name of the author, the tabs and the lists of the browser are blurred.
- **GitHub Pages, not Cloudflare Pages, for the landing page.** Both are free and fast enough for one page. Pages keeps the
  code, the releases and the page in one place, with no other account, token or secret; Cloudflare would only help with a
  domain of its own, which Earshot does not have. The link to the repository at the top is the mark of GitHub in a round
  button, as GitHub allows its logo to be used: to link to GitHub.
- **A security review before going public.** Four reviews of the code, one per area (the network and its tokens, the remote
  view and the media, installing and updating, the pages). Nothing was open to the internet or to other devices without a
  token; what they found needed a paired phone, another Windows account, a page open on the PC or a broken download. Fixed:
  - The panel opened with the admin token in its address, so the history of the browser kept it forever. Now the address
    carries a code that works once, for two minutes, and the page trades it for the token.
  - Through Tailscale only the tailnet comes in: a request from the internet (through a Funnel somebody opened) is refused,
    and the panel says that Funnel is open. The API also needs `Sec-Fetch-Site: same-origin` from browsers, because the other
    devices of the tailnet are the same site for cookies.
  - Wrong pairing links no longer count towards the limit (any page could open `/pair` with junk and block pairing), and
    pairing with the link or the code ends the other one.
  - An update is downloaded to a file of its own and only replaces the checked one once it is checked too.
  - Programs start by their full path, never by a bare name that Windows would look for in Downloads first, and FFmpeg is not
    taken from the folder of the program. The FFmpeg of the settings must be a program on a disk of this PC.
  - The installer of the audio cable is checked against the registration number of its author's company, not a name.
  - A fake player downloads one cover at a time and writes at most ten lines to the log; the log of a day stops at 20 MB.
  - The MCP server cuts titles and tells the assistant that they are data.
  - The workflow of the landing page uses actions fixed by their commit.
- **Kept, on purpose:** the remote view offers every window, File Explorer and consoles included, because the author wants
  to use them from the phone. Somebody holding the unlocked phone could do that, but could also do worse with the phone
  itself, so that case is left to the lock of the phone. *Keep the PC awake* stays on all the time, because the phone has to find the PC from away; the
  remote view does nothing on a locked PC, so SECURITY.md asks to lock it by hand. Any page on the PC can still talk to the
  player bridge (the protocol has no keys, and the origin of the real players varies); `bridge.allowedOrigins` closes it for
  those who want. Another Windows account on the same PC can take the ports while Earshot is not running; that is written
  down as a limit, not solved.

## M20. The Spicetify extension, installed from the panel

- **Spicetify is named; the music services are still not.** Playlists and search need the Earshot extension, and a user
  cannot find it if nothing says where it plugs in. Spicetify is an open source tool, so naming it says what the extension
  is for without naming a service. The panel and the phone only name it as text, with no logo; the README says Earshot is not
  affiliated. `.forbidden-words` no longer lists it.
- **One extension, not two.** The extension speaks everything the stock WebNowPlaying extension does (state, controls, like)
  plus the library, and fixes what that one does wrong (a like state that is only refreshed on a track change, an empty
  title after starting, reconnecting without a pause). Both at once would fight for the port of the bridge, so installing ours
  turns the stock one off.
- **Its own repository**, `davidxx04/earshot-spicetify`, MIT. It names the tool it is for and calls the internal APIs of the
  player, which change with its versions; Earshot stays generic and is not broken by them. The Spicetify Marketplace lists it
  because the repository is public, has the topic `spicetify-extensions` and a `manifest.json`.
- **One button in the panel.** When Spicetify is on the PC (`spicetify.exe` on the PATH or in its own folder) and the
  extension is not on, the overview offers it, after the setup of the PC and the first phone. The button downloads the
  latest release of the extension, checks that it is signed with the same key as Earshot (a script that runs inside the
  player must not come from whoever got into the account), writes it to the extensions folder of Spicetify, runs
  `spicetify config extensions` to turn the stock one off and this one on, and `spicetify apply`, which restarts the player.
  If Spicetify fails, the panel shows its last line. Never in safe mode, and the tests use a fake GitHub and fake commands.
- **The phone suggests it until it is there.** The old line ("Connect your player via WebNowPlaying to enable likes") is
  gone. Now the phone says "Using Spicetify? Add the Earshot extension…" with a link to how to install it, whenever no player
  with the library is connected and the config of Spicetify does not turn the extension on. A player with only the stock
  extension still gets the line: it has likes but no playlists or search. The link goes to the README of the extension and not
  to the panel, because the phone may be far from the PC.
- **Installed twice** (from the Marketplace and from the panel), only the first copy connects: the second one sees the
  first and stops.
