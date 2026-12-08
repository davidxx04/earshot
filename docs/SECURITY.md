# Security model

Earshot can play what your PC plays, control your player, and use one window of your PC. This is what protects it, and what it does not
protect against.

## What an attacker could be

| Who | What stops them |
|---|---|
| Anybody on the internet | Nothing listens on the internet. The server is on `127.0.0.1`, and `tailscale serve` only publishes inside your tailnet. Funnel is never used |
| Somebody on the same wifi | Every port only listens on loopback. Traffic with the phone is encrypted by Tailscale and, on top, by HTTPS |
| Another device of your tailnet | It can reach the address, but every request needs the token of a paired phone |
| A web page open in your browser | `Origin` and `Host` checks, no CORS, `SameSite=Strict` cookie, and a header (not a cookie) for the panel |
| A web page that points its own domain at 127.0.0.1 (DNS rebinding) | `Host` must be loopback or the MagicDNS name of this PC |
| Somebody who sees the QR or the code | Both work once and expire (10 and 5 minutes). Five mistakes kill a code, ten failures in a minute block pairing for a while |
| Somebody who reads `config.json` | It only has SHA-256 hashes of 256-bit random tokens |
| Somebody who finds your unlocked phone | They can use Earshot. Remove the phone in the panel: it is disconnected at once |
| A program running as your Windows user | **Not protected.** It can already do everything Earshot can |

## Tokens

- **Phone:** 256 random bits. Cookie `__Host-earshot`: `HttpOnly`, `Secure`, `SameSite=Strict`, no `Domain`. The PC stores
  its SHA-256. A slow hash is not needed because the token is not a password: it cannot be guessed.
- **Panel and MCP:** 256 random bits in `%APPDATA%\Earshot\admin-token`, which only your Windows user can read. The tray opens the panel
  with it after the `#`, which is never sent to a server, and the page removes it from the address.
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
- What you *can* do inside the chosen window has no limit. Choose a media app, and not a terminal.

## The player bridge

A local protocol without authentication, by design of the protocol: any program or web page of the PC can pretend to be a player. The
worst it can do is show a fake title:

- Texts are limited and never interpreted, messages are limited to 8 KB (1 MB for an answer about the library, only from a player that
  offered one, and with at most 500 items), and at most 16 players are connected.
- Pictures of lists and songs follow the rules of covers. The phone asks for them by a key, and only pictures a player named have one.
- Covers are downloaded by the host with strict rules: only http and https, only public addresses (checked after resolving the
  name, on the very address used to connect), only image types, 5 MB at most, 3 redirects at most. Otherwise a fake player could use
  Earshot to reach your router.
- `bridge.allowedOrigins` in the config limits which browser origins can connect.

## The pages

Both apps are served with a strict content security policy (own scripts only, no frames, no other sites), `nosniff` and no referrer. The
panel and the phone app are separate builds: the public port does not contain the code of the panel.

## Installing

- `install.ps1` checks the SHA-256 published in the release before running anything.
- Tailscale comes from winget. FFmpeg comes from the releases of its author, always the same version, and it is only used if its SHA-256
  is the one written in the code of Earshot (the one winget publishes for that file). The audio cable comes from its official site over
  HTTPS, and its installer only runs if its digital signature is valid and belongs to its author.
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
- The old exe is kept until the new one has started; if it cannot start, the old one goes back to its place.
- Losing the private key means that installed copies stop updating (the new key would need a manual install). Leaking it means
  publishing a version with a new key and asking everybody to install it by hand.

## Reporting a problem

Open a private security advisory in the GitHub repository.
