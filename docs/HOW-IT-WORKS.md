# How it works

A plain explanation of every piece and of the path the data follows. Start here before reading the code.

## The two halves

- **The host** is one program on the PC (`Earshot.exe`). It captures, encodes, controls, and serves web pages.
- **The phone app** is a web page that the host itself serves (a PWA). The phone installs nothing else, and does nothing heavy.
- **The panel** of the PC is another page of the host, on `127.0.0.1` only. The tray opens it in a window of its own (a
  browser built on Chromium started with `--app`, see `PanelWindow`), so it looks like the program it is; with no such browser,
  in a tab.

They talk over three kinds of connection: plain HTTP requests (orders, covers, pairing), one HTTP response that never ends (the
audio), and two WebSockets (the state of the player, and the remote view).

## Getting from the street to the PC

The host only listens on `127.0.0.1`, which is the PC itself. Tailscale joins your own devices in a private network, and
`tailscale serve` puts an HTTPS address in front of the host *inside that network*. The phone opens that address. Nothing is
open to the internet.

A consequence worth remembering: requests that come from the phone reach the host **from 127.0.0.1**, because Tailscale
forwards them. So "it comes from localhost" proves nothing, and every request is checked. It is also why the settings panel lives on
a different port, which Tailscale is never pointed at.

## The audio path

```
app → "CABLE Input" (default output) → "CABLE Output" → WASAPI capture → 16-bit PCM
    → FFmpeg (one per quality in use) → fragmented MP4 → HTTP → fetch → Media Source Extensions → <audio>
```

1. **The virtual cable** is a fake sound card: what goes in one end comes out of the other as if it were a microphone. While
   somebody listens, the host makes it the default output of Windows, so the apps play there and the speakers stay silent. It
   saves the previous output first, and puts it back when nobody listens (`OutputSwitchService`).
2. **Capture** (`AudioSources.cs`). If there is no cable, it records whatever the default output plays.
   **Level** (`AutoLevel`): the phone gets the volume of the player, and a player at half volume sounds quiet on a phone at its
   loudest. Quiet audio is raised, up to 18 dB, never past the top, and audio that already reaches the top passes as it is.
3. **Silence filler** (`SilenceFiller`). Windows delivers *nothing* when nothing plays, and a stream with no data stalls the
   phone. This adds exactly the silence that is missing so that time always advances.
4. **Encoders** (`AudioHub`, `AudioLane`). One FFmpeg per quality, shared by all its listeners. Its output is cut into fragments
   of 0.2 s (`Fmp4Splitter`), and each listener has its own queue. A new one gets the header and the last 1.2 s (1.7 s in FLAC) at once, so
   its buffer starts full.
5. **The phone** (`audioEngine.ts`) reads the stream with `fetch` and feeds it to Media Source Extensions. This gives full control
   of the buffer: jump to live when it is late, join a new connection with the old one without a gap, and change quality without
   stopping.

Why not just `<audio src="...">`? Because Chromium reads in large blocks, and silence compresses so well that a block never
fills: the player would stop. It was measured; see DECISIONS.md.

## Now playing

`IMediaController` is the interface of "something that knows what is playing and can control it". There are two real ones:

- **Player bridge** (`PlayerBridge`): a small WebSocket server that speaks WebNowPlaying, a public protocol many players already
  have an integration for. It is the only one that offers likes. The [Earshot extension for Spicetify](https://github.com/davidxx04/earshot-spicetify)
  also speaks its library part (playlists, search), and `PlayerExtensionInstaller` installs it from the panel.
- **Windows media controls** (`SystemMediaController`): what any app publishes in Windows. It is the fallback.

**Opening the player.** `SystemMediaController` remembers the last three apps that played (`PlayerApps`, saved in the config), each
with the exe that was sounding when it started to play (`AppProcess`). The same exe is the same app, whatever id Windows gave it, and only
programs with windows that are not web browsers are kept (`AppProcess.CanOffer`). While nothing is open, the state carries them and the
phone offers *Open …*; `POST /api/players/open` starts only an app on that list.

`MediaRouter` picks: if a player is connected to the bridge, the bridge is in charge. The result is a `MediaSnapshot`, the
same for everybody, with a list of what can be done (`MediaCapabilities`). The phone hides the rest.

Every change is pushed to the phones by `StateHub` over a WebSocket. Orders go the other way as `POST /api/media/next` and so on.

**Likes feel instant** because the phone shows the heart at once and corrects it later if the player says otherwise
(`store.svelte.ts`, "optimistic").

**The delay** is what the phone keeps in its buffer: about 1 s in Opus and 1.5 s in FLAC, plus a fragment. A stall on the way adds its
length; if that goes over 3 s, the phone jumps back to live.

**The lock screen** works through the Media Session API. When you pause on the phone, the `<audio>` element pauses at once (what is still
in the buffer was played on the PC before the pause) and the player of the PC pauses too. The stream stays open, and while paused the
position follows live, so playing again starts with the least delay. The element really pauses so that what the lock screen shows is what
happens: with the element playing under a "paused" lock screen, its play button did not work. If the PC plays by itself, or the remote
view is opened, the phone sounds again.

## The library

If the player says it can (see `docs/PLAYER-BRIDGE.md`), the phone shows two more buttons: **Playlists** and **Search**. The phone asks
`/api/library/...`, `PlayerLibrary` turns that into a `LIBRARY_ASK` for the player through `PlayerBridge.AskLibraryAsync`, and waits for
the `LIBRARY_RESULT` with the same id. Pictures come through the PC, like covers.

Opening a list does not play it: it shows **Play all** and its songs. A tap on a song plays it (inside its list, or alone if it comes
from a search), and the phone starts listening if it was not. The heart and the queue button act on that song. Lists arrive in pages of
100 while scrolling. The phone's back button goes back one screen (`history.pushState`), and the bar of what sounds at the bottom goes
back to the player from any of them.

A long press on a song (in a list, or the one of the player screen) opens its menu: add it to a playlist, queue it, like it. For the song of
the player screen the phone first asks which one it is (`now`), since the bridge only says its title.

## What happens when the signal is lost

`PresenceMachine` is a small state machine with no Windows code at all, so it is tested with a fake clock:

1. Somebody listens → switch the output to the cable.
2. Nobody listens for 20 s and the player was playing → pause it and remember "I paused it", then put the output back.
3. Somebody comes back within 6 h → switch the output **first**, then resume. If the user paused it, it stays paused.

How does the host know that the phone is gone? A phone that loses its signal closes nothing. The WebSocket has protocol-level
pings every 5 s that the browser answers by itself; if one is not answered in 10 s, the phone is gone, and its audio stream is closed
too (`ListenerTracker`, `StateHub`).

## The remote view

```
window → Windows.Graphics.Capture → crop to the client area → FFmpeg H.264 → FLV → Annex B → WebSocket → WebCodecs → canvas
finger → gesture recognizer → WebSocket → checks → SendInput → window
```

- **Nothing runs until it is opened.** Opening it wakes the display (a window is not drawn while it is off), brings the window to the
  front and starts capturing.
- Windows only delivers a frame **when the window changes**. The phone acknowledges each picture when its decoder takes it, and the
  host keeps at most three on their way (`FrameGate`), so a slow network or a slow phone lowers the frame rate instead of adding delay.
- **Picture quality**, chosen in the view: Maximum (up to 2560 pixels wide, 8 Mbps), High (1600, 4 Mbps) and Saver (1280, 1.5 Mbps).
  *Auto* is High on wifi and Saver on mobile data or through a relay. Smaller pictures travel and decode sooner.
- FFmpeg writes **FLV** only because its packets say how long they are, so a picture can be sent as soon as it is ready
  (`FlvReader`). The phone decodes it with WebCodecs, or receives JPEG pictures if the browser has no WebCodecs.
- **Gestures** (`gestures.ts`): two fingers move the view; one finger uses the window. A tap waits 250 ms to see if it becomes a
  double tap.
- **Coordinates** travel as numbers from 0 to 1 over the content of the window (`Viewport` on the phone, `CoordinateMapper` on the
  PC). The process is "per-monitor DPI aware", so Windows gives real pixels and no scale factor is needed.
- **Safety** (`InputInjector`): before every click, the point must be inside the window, the window must be in front, and that pixel
  must really belong to it.
- **The keyboard of the phone** comes up with the keyboard button, which focuses a hidden text box (`TextInput`). What is typed
  there goes to the window as text, and its Backspace as the key. The keys of the bar do not take the focus from that box.

- **A locked PC** shows nothing and accepts nothing. The host asks Windows once per second while the view is open (`LockWatch`), tells
  the phone, and goes on by itself when it is unlocked.

## Direct or through a relay

Tailscale joins the phone and the PC directly when the networks in between allow it, and through one of its servers when they do not. The
second is slower, and worth knowing when something cuts out. The host asks `tailscale status` every 20 s while a phone is connected, finds
the phone by the address that Tailscale puts in `X-Forwarded-For`, and tells it. Every connection starts through a relay for a moment, so it
only counts the second time (`ConnectionWatch`). The sound stays in the quality chosen either way (High unless the user picks another).

## Pairing

The panel goes step by step (`phoneSteps.ts`): if no phone is connected to the tailnet, it shows the code to install Tailscale and the
account to sign in with. As soon as `tailscale status` lists a phone that is connected, it shows the code of this PC, and when the phone is
paired it says so.

The panel shows a QR with a one-time token after the `#`, which browsers never send to a server. The app reads it, exchanges it for a
permanent cookie, and removes it from the address. The PC stores only the hash of the cookie.

## The assistant

Each thing that has to be in place is an `ISetupStep`: it can *check*, *explain* what it would do, and *run*. *Continue* is just
running them in order (`SetupRunner`). The first one copies the program to `%LOCALAPPDATA%\Earshot`, so it does not matter which folder it
was opened from. Since they only look at the real state, it can be run again at any time, and it
continues by itself after a restart. The dry run only checks and explains.

There is one button. Whatever the user has to do (a Windows prompt, signing in, enabling Serve in a page of Tailscale, a restart) is
said in a box above the list, in the language of the panel (`setupGuide.ts`), with the page or the restart one press away. A step that
needs a page opens it by itself and waits for it: `tailscale serve` is run again every few seconds until Serve is enabled, so nothing
has to be pressed here afterwards. When the route exists, the host visits it once, because Tailscale gets the HTTPS certificate on
the first visit and that can take longer than the phone waits.

The page to connect a phone shows no code while this PC cannot be reached from the tailnet: only *Continue*, which leads here. The
overview says what is missing in the same way.

Earshot starts when the user signs in to Windows, not before: the audio, the windows and the player belong to that session. After a restart
nobody can listen until somebody signs in, so the panel and the phone say when Windows is waiting to restart.

## Updates

`Updater` looks at the latest release on GitHub two minutes after starting and then every six hours. If it is newer it downloads
`Earshot.exe` and its `.sig` next to the program (`Earshot.exe.new`) and checks the signature and the version inside (see
`docs/SECURITY.md`). When nobody is listening and the remote view is closed: the running exe becomes `.old`, the new one takes its
place and starts with `--after-update <pid>`, and this process ends. The new one waits for the old one to end, takes over and deletes
`.old`; if its servers cannot start, it puts the old one back. The phone shows "Updated to ..." once.

To publish a version: raise `<Version>` in `host/Directory.Build.props`, commit, and run `scripts/release.ps1`.

## Everything dangerous is in one place

`SystemServices` holds every object that can change something outside of Earshot: the audio output, the power state, the start with
Windows, other programs. `--safe` and the tests replace all of them with fakes, so nothing on the PC can change.

## Where to find things

| If you want to change... | Look at |
|---|---|
| A rule or a calculation | `host/src/Earshot.Core` (and its test in `host/tests/Earshot.Tests/Core`) |
| Something about Windows | `host/src/Earshot.Host/{Audio,Media,Remote,Power}` |
| The API or who can enter | `host/src/Earshot.Host/Web` |
| What the phone shows | `web/src/app` |
| The settings panel | `web/src/admin` |
| The landing page | `site` (plain HTML and CSS, published by `.github/workflows/site.yml`) |
| Playlists and search | `PlayerLibrary.cs`, `LibraryProtocol.cs`, `web/src/app/library` |
| Updates | `Updater.cs`, `ReleaseSignature.cs`, `scripts/release.ps1` |
| How everything is connected | `HostApp.cs`, the only file that knows all the others |
