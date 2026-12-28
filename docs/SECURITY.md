# Security model

Earshot can play what your PC plays, control your player, and use one window of your PC. This is what protects it, and what it does not
protect against.

## What an attacker could be

| Who | What stops them |
|---|---|
| Anybody on the internet | Nothing listens on the internet. The server is on `127.0.0.1`, and `tailscale serve` only publishes inside your tailnet. Funnel is never used, and if somebody opens one to Earshot anyway, the panel says so and every request from outside the tailnet is refused |
| Somebody on the same wifi | Every port only listens on loopback. Traffic with the phone is encrypted by Tailscale and, on top, by HTTPS |
| Another device of your tailnet | It can reach the address, but every request needs the token of a paired phone. Its pages count as the same site for the browser, so the API also needs the browser to say that the request comes from the app itself (`Sec-Fetch-Site`) |
| A web page open in your browser | `Origin`, `Host` and `Sec-Fetch-Site` checks, no CORS, `SameSite=Strict` cookie, and a header (not a cookie) for the panel |
| A web page that points its own domain at 127.0.0.1 (DNS rebinding) | `Host` must be loopback or the MagicDNS name of this PC |
| Somebody who sees the QR or the code | Both work once and expire (10 and 5 minutes), and pairing with one ends the other. Five mistakes kill a code, and after ten wrong codes in a minute codes wait a while. A wrong link counts for nothing: it cannot be guessed, so nobody can block pairing with them |
| Somebody who reads `config.json` | It only has SHA-256 hashes of 256-bit random tokens |
| Somebody who finds your unlocked phone | **Not protected.** They can use Earshot, the remote view of any window included, as they could use anything else on the phone. Remove the phone in the panel: it is disconnected at once |
| Another Windows account on this PC | **Partly.** Loopback ports are shared by every account. One that takes the ports of Earshot while Earshot is not running gets what a phone or the MCP server sends there. Do not share the PC with accounts you do not trust |
| A program running as your Windows user | **Not protected.** It can already do everything Earshot can |

## Tokens

- **Phone:** 256 random bits. Cookie `__Host-earshot`: `HttpOnly`, `Secure`, `SameSite=Strict`, no `Domain`. The PC stores
  its SHA-256. A slow hash is not needed because the token is not a password: it cannot be guessed.
- **Panel and MCP:** 256 random bits in `%APPDATA%\Earshot\admin-token`, which only your Windows user can read. The tray opens the panel
  with a launch code after the `#` instead: it works once, for two minutes, and the page trades it for the token and removes it from
  the address. So neither the command line of the browser nor its history ever holds anything that opens the panel. The panel
  keeps the token for its tab only. Whoever has the token can do everything the panel does, FFmpeg included, so its path must be
  a program on a disk of this PC.
- **Pairing link:** 256 random bits after the `#`, one use, 10 minutes.
- **Pairing code:** 6 digits, one use, 5 minutes, 5 attempts.

## Coming from localhost proves nothing

Tailscale forwards the requests of the phone, so the host sees them arrive from `127.0.0.1`. Every endpoint is checked the same way,
and the settings panel is on a different port, which no route points at.

## The remote view

- Off until a paired phone opens it. The tray icon turns red while it is open. One phone at a time.
- It only sends the content of the chosen window.
- Input is limited to that window: points outside of its client area are ignored, as are points covered by another window, and the keyboard
  only works if the window is in the foreground.
- It cannot control programs that run as administrator: Windows does not allow it.
- The phone can choose any window of the PC, File Explorer and consoles included: that is what it is for. What you *can* do
  inside the chosen window has no limit.
- Input is ignored while the PC is locked. With *Keep the PC awake* on (the default, so the phone finds the PC from away),
  Windows never sleeps and so never locks by itself: lock it (Windows key + L) when you leave it.

## The player bridge

A local protocol without authentication, by design of the protocol: any program or web page of the PC can pretend to be a player.
Then it can show a fake title, receive the orders of the phone and what it searches in the library, but nothing more:

- Texts are limited and never interpreted, messages are limited to 8 KB (1 MB for an answer about the library, only from a player that
  offered one, and with at most 500 items), and at most 16 players are connected.
- Pictures of lists and songs follow the rules of covers. The phone asks for them by a key, and only pictures a player named have one.
- Covers are downloaded by the host with strict rules: only http and https, only public addresses (checked after resolving the
  name, on the very address used to connect), only image types, 5 MB at most, 3 redirects at most. Otherwise a fake player could use
  Earshot to reach your router.
- One cover is downloaded at a time for each player; only the newest one it asked for meanwhile waits.
- The errors a player reports go to the log on one line each, ten at most for each connection. The log of a day stops growing at
  20 MB.
- `bridge.allowedOrigins` in the config limits which browser origins can connect.
- The MCP server tells the assistant that titles and app names are data written by the media apps, cuts them to 200 characters and
  keeps them on one line.

## The pages

Both apps are served with a strict content security policy (own scripts only, no frames, no other sites), `nosniff` and no referrer. The
panel and the phone app are separate builds: the public port does not contain the code of the panel.

## Installing

- `install.ps1` checks the SHA-256 published in the same release before running anything. That catches a broken download, not
  somebody who controls the GitHub account; the signature of the updates does (see below).
- Every program Earshot starts is started by its full path (a bare name is looked for first in the folder of the program, which
  on the first run is Downloads), and FFmpeg is never taken from that folder.
- Tailscale comes from winget. FFmpeg comes from the releases of its author, always the same version, and it is only used if its SHA-256
  is the one written in the code of Earshot (the one winget publishes for that file). The audio cable comes from its official site over
  HTTPS, and its installer only runs if its digital signature is valid and its certificate states the registration number of the
  company of its author (a name could be taken by another company; that number cannot).
- The code to install Tailscale on the phone is the address of its page in the store, written in the code of Earshot.
- Nothing needs administrator rights except the installers of Tailscale and of the audio driver, for which Windows asks.

## Updates

The installed copy updates itself from the releases of the GitHub repository. Whoever got into that account could publish anything,
so that is not enough:

- Every `Earshot.exe` is signed (ECDSA P-256 over SHA-256) with a private key that is only on the PC of the author, never in the
  repository. Earshot carries the public key (`ReleaseKeys.cs`) and deletes a download whose signature does not match it.
- The version written inside the exe has to be the one of the release, and newer than the running one. So an old signed version cannot
  be sent back to bring back an old bug.
- Only https, at most 300 MB. Only the installed copy updates, never a build from source, and never in safe mode.
- A download goes to a file of its own and becomes the update only once it is checked: a download cut halfway is never taken for
  one that was checked before.
- The old exe is kept until the new one has started; if it cannot start, the old one goes back to its place.
- Losing the private key means that installed copies stop updating (the new key would need a manual install). Leaking it means
  publishing a version with a new key and asking everybody to install it by hand.

## The Spicetify extension

The panel can install the Earshot extension in Spicetify, which then runs inside the player with its access to the account of
the music service. So the script is held to the same rule as an update: the panel downloads it from the latest release of its
repository (only https, at most 2 MB) and writes it only if it is signed with the same key as `Earshot.exe`. It happens only when
the user presses the button, never in safe mode, and the only commands run are `spicetify config extensions …` and
`spicetify apply`, by the full path of `spicetify.exe`. The extension itself only talks to `ws://127.0.0.1:8974`.

## Release tooling

- The private key of the releases is in `local/`, which git ignores, as it does every `.pem` and `.pfx`.
- The workflow that publishes the landing page uses actions fixed by their commit, not by a tag that could move.

## Reporting a problem

Open a private security advisory in the GitHub repository.
