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
title bar cannot be pressed by mistake.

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
sense over the whole client area.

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
- **The steps are written to the log**, so *Log* shows where it stopped.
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

## M11. Less delay in what you do, and only the app (on trial)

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

## M12. Phones connect over WebRTC instead of Tailscale (on trial)

Tailscale worked, but it was a second app on the phone, an account, a VPN to keep on, and several steps in the setup. The delay of the
remote view and of the orders also came largely from the way there: TCP inside a VPN, and through a relay of Tailscale when the networks
did not let the phone and the PC meet.

- **Decision:** the phone and the PC open a WebRTC connection between them, and a small Cloudflare Worker (`signal/`) serves the app and
  introduces them. Nothing to install on the phone, no account for the user, and UDP straight from one to the other, as game streaming
  does.
- **Decision:** the connection carries what the app already used. The phone opens data channels (`rpc`, `ws /path`, `get /path`) and
  the host turns them into requests to its own public server on loopback (`PeerTunnel`). The server, its checks, the audio in FLAC or
  Opus with Media Source Extensions, and the remote view with WebCodecs stay as they were.
- **Discarded:** WebRTC media tracks for the audio and the picture. Their audio is Opus only, so no lossless, and Android does not show
  the controls of the lock screen for them. The picture could go as a video track later, if the data channel turns out to be the limit.
- **Library:** libdatachannel through DataChannelDotnet (MPL-2.0 and MIT), native, used widely, about 10 MB more in the exe.
  SIPSorcery is pure C#, but its license adds a restriction of use that does not fit an open source project.
- **Security:** the QR carries the public key of the PC. The PC signs its answer, which has the fingerprint of the encryption, and the
  phone refuses one it did not sign, so the Worker can neither read nor pretend. Only the owner of the key can take the room of the PC,
  whose name comes from the key. The pairing token and the token of the phone go inside the encrypted connection. The 6-digit code is
  gone: without the key of the QR the phone cannot find the PC.
- **Signs of life:** pings every 2 s on `rpc`. The PC closes a silent phone after 12 s, the phone after 9 s, and closing the app
  closes the connection at once.
- **Firewall:** a step of the setup lets UDP in for this program. Without it Windows asks the first time a phone connects.
- **What it costs:** a server on the internet (free plan of Cloudflare Workers and Durable Objects; it only carries introductions), and
  networks where no direct pair works need a TURN relay, which is not set up yet: the Worker hands out credentials of Cloudflare's
  TURN server as soon as it has a key.
- **On trial:** the version is a product of its own (`Product.cs`: "Earshot P2P", ports 47831 and 47832, its own folders, shortcut and
  start with Windows), so it can be installed next to the one with Tailscale and both can be compared. Tailscale is still in the code
  until one of them is chosen.
- **Tests:** the end to end tests start a local copy of the Worker (`wrangler dev`). Playwright cannot route data channels, so the
  tests that changed what the phone sees do it at the edge of the browser API (`e2e/tunnel.ts`), and losing the signal is a switch of
  the host in safe mode, which stops everything without closing anything, like a real loss.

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
