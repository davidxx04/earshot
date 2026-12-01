# How it works

A plain explanation of every piece and of the path the data follows. Start here before reading the code.

## The two halves

- **The host** is one program on the PC (`Earshot.exe`). It captures, encodes, controls, and serves the settings panel.
- **The phone app** is a web page (a PWA) served by a small Cloudflare Worker (`signal/`), which also introduces the phone to its PC.
  The phone installs nothing else, and does nothing heavy.

They talk over one direct WebRTC connection. Inside it go the same three kinds of exchange the app always used: plain requests
(orders, covers, pairing), one response that never ends (the audio), and two WebSockets (the state of the player, and the remote
view).

## Getting from the street to the PC

```
phone --offer--> Worker (room of the PC) --> PC        the introduction: a few small messages, then the Worker leaves
phone <---------- WebRTC, direct (UDP) ----------> PC  everything else: audio, picture, orders
```

1. **The room.** The PC has a key of its own (`HostIdentity`, `peer-key.pem` in its data folder). The name of its room in the Worker
   comes from the public half, and only the owner of the private half can take it: the PC signs the name and the time when it connects
   (`SignalingClient`). It stays connected to its room all the time, with a ping every 30 s that does not wake the Worker up.
2. **The QR** carries the public key and a one-time token, after the `#`, which browsers never send anywhere. So the phone knows which
   room to knock on, and who has to answer.
3. **The introduction.** The phone opens the room, sends an offer and its candidates (the addresses where it can be reached), and the
   PC answers. The answer carries the fingerprint of the encryption of the connection, and the PC signs it: the phone refuses an answer
   that its PC did not sign. So the Worker cannot read anything, nor pretend to be the PC.
4. **The connection.** Both try their addresses against each other (ICE, with the STUN servers of Cloudflare and Google to learn their
   public ones) and keep the first pair that works. On the same wifi that is the local address; elsewhere, usually the public one of
   each router. When no pair works (some mobile networks), a TURN relay is needed: the Worker hands out credentials of Cloudflare's
   TURN server once it has a key (`TURN_KEY_ID`, `TURN_KEY_TOKEN`).
5. **The tunnel.** The phone opens data channels, and the host turns each one into what the app used before, made on the PC itself
   against the public server on loopback, with the token of the phone as its cookie (`PeerTunnel`): `rpc` for requests and responses,
   `ws /path` for a WebSocket and `get /path` for the audio. Messages travel in fragments of 60 KB (`TunnelFrames`, `frames.ts`). So the
   server, its checks and everything behind it stay as they were.

The host still only listens on `127.0.0.1`. Requests from the phones reach it **from 127.0.0.1**, through the tunnel, so "it comes from
localhost" proves nothing, and every request is checked. The settings panel lives on a different port, which the tunnel never
reaches: it only forwards paths that start with `/api/`, to the public port.

**Signs of life.** The PC pings on `rpc` every 2 s and the phone answers. Silence of 12 s on the PC, or 9 s on the phone, means that the
other side is gone, even though nothing was closed: a phone that loses the signal closes nothing. Closing the app closes the
connection properly, so the PC knows at once.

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
  have an integration for. It is the only one that offers likes.
- **Windows media controls** (`SystemMediaController`): what any app publishes in Windows. It is the fallback.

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

- **A locked PC** shows nothing and accepts nothing. The host asks Windows once per second while the view is open (`LockWatch`), tells
  the phone, and goes on by itself when it is unlocked.

## Direct or through a relay

The phone reads which pair of addresses the connection chose (`getStats`) and says *Direct* or *Relay* in the sheet of the stream. A relay
is slower, and worth knowing when something cuts out. With a relay, *Auto* uses Opus instead of lossless.

## Pairing

The panel shows the QR as soon as this PC is in its room (`phoneSteps.ts`), and says when the phone is paired. The QR has the key of the PC
and a one-time token after the `#`. The app keeps the key, connects, and exchanges the token for a permanent one, which it keeps too: there
is no cookie between the phone and the PC, so the tunnel adds it to every request. The PC stores only the hash. There is no code to type:
without the key from the QR, the phone could not find the PC.

## The assistant

Each thing that has to be in place is an `ISetupStep`: it can *check*, *explain* what it would do, and *run*. *Continue* is just
running them in order (`SetupRunner`). The first one copies the program to `%LOCALAPPDATA%\Earshot`, so it does not matter which folder it
was opened from. Since they only look at the real state, it can be run again at any time, and it
continues by itself after a restart. The dry run only checks and explains.

There is one button. Whatever the user has to do (a Windows prompt, a restart) is said in a box above the list, in the language of the
panel (`setupGuide.ts`), with the restart one press away. One of the steps lets the packets of the phones in through the Windows firewall
(UDP, only for this program): otherwise Windows would ask the first time a phone connects, when nobody is at the PC to answer.

The page to connect a phone shows no code while this PC is not in its room (no internet): it says so, and the code appears by itself.

Earshot starts when the user signs in to Windows, not before: the audio, the windows and the player belong to that session. After a restart
nobody can listen until somebody signs in, so the panel and the phone say when Windows is waiting to restart.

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
| How everything is connected | `HostApp.cs`, the only file that knows all the others |
