<img src="web/public/icons/icon.svg" alt="" width="96">

# Earshot

**Hear your PC from your phone, wherever you are.** Earshot streams whatever your Windows PC is playing to your Android phone,
lets you control the player (play, skip, like, queue...), and opens a remote view of any window when you need it.

It works with any app, because it captures the audio of the PC. No accounts, no servers of ours, no ads: your phone talks
directly to your PC through your own [Tailscale](https://tailscale.com) network.

Tailscale is there because Earshot is still young: it gives a private, encrypted connection without running any server. If
enough people use Earshot and ask for it, it can be replaced with a connection of its own that needs no extra app (that needs a
relay server, which only pays off with enough users).

**[Website](https://davidxx04.github.io/earshot/) · [Download for Windows](https://github.com/davidxx04/earshot/releases/latest/download/Earshot.exe)**

| The app on the phone | The panel on the PC |
|---|---|
| <img src="site/images/phone.webp" alt="The app on the phone, playing Für Elise from the PC" width="260"> | <img src="site/images/panel.webp" alt="The panel of Earshot on the PC, with one phone connected" width="560"> |

## Features

- **Audio of the whole PC**, in Opus at 192 kbps by default, or lossless (FLAC) or Opus at 96 kbps if you choose.
- **Survives the street**: reconnects by itself when you go from wifi to mobile data, jumps back to live if it falls behind,
  and pauses the player if the connection is lost, so you do not miss the song.
- **Lock screen and headphone buttons**, with cover, title and progress.
- **Likes, shuffle, repeat and seek** for any player with a WebNowPlaying integration, and the standard Windows
  media controls for everything else.
- **Silent speakers**: while you listen, the sound goes to a virtual audio cable. When you stop, your output comes back.
- **Your playlists and search on the phone**, if your player has an extension that speaks the library part of the bridge: open a
  list, play it all or one song, like or queue any song, and a long press on a song adds it to a playlist.
- **Works best with [Spicetify](https://spicetify.app)**: the [Earshot extension](https://github.com/davidxx04/earshot-spicetify)
  gives the phone likes, playlists and search. The panel installs it with one button when it finds Spicetify on the PC.
- **Updates by themselves**: the installed copy downloads new versions, checks that they are signed by the author and installs
  them when nobody is listening.
- **Remote view on demand**: see one window of the PC and use it with taps, double taps, long press, scroll, pinch zoom and the
  keyboard of the phone. Nothing runs until you open it, and nothing is sent while the window does not change.
- **An app on your phone without a store**: it is a PWA.
- **Controllable from Claude** through MCP.

## Quick start

1. Download [Earshot.exe](https://github.com/davidxx04/earshot/releases/latest/download/Earshot.exe), open it and press **Next**.
2. Do what the panel says: accept the Windows prompts, sign in to Tailscale, and enable Serve in the page that opens.
3. Restart if the audio driver asks for it (Earshot continues where it was).
4. Scan the first code with the phone: it installs Tailscale. Sign in with the **same account**, and the second code appears.
5. Scan the second code: the phone is connected. Press **Install**.
6. Using Spicetify? The panel offers the Earshot extension: press **Install** for likes, playlists and search.

The program is not signed yet, so Windows may say that it does not know it: **More info → Run anyway**. From PowerShell, with the SHA-256
checked for you: `irm https://raw.githubusercontent.com/davidxx04/earshot/main/install.ps1 | iex`. After that it updates by itself (it can be turned
off in *Settings*).

Earshot is not affiliated with Spicetify or with any music service.

## If the phone cannot find your PC

Most of the time, Tailscale is off. The app says so and links to these same steps, which work without the PC.

| 1. On the phone | 2. On the PC |
|---|---|
| <img src="docs/images/tailscale-phone.svg" alt="The Tailscale app on a phone, switched on" width="220"> | <img src="docs/images/tailscale-pc.svg" alt="The Tailscale menu by the clock of Windows, with Connect" width="260"> |
| Open Tailscale and switch it on. | Click the Tailscale icon by the clock → **Connect**. |

**If it turns off by itself on Android:** Settings → Network → VPN → Tailscale ⚙ → turn on **Always-on VPN**. If it still does,
set the battery use of Tailscale to *Unrestricted*.

## How it works

```mermaid
flowchart LR
  subgraph PC [Windows PC]
    apps[Any app] --> cable[Virtual audio cable]
    cable --> capture[Capture] --> audio[FFmpeg: FLAC / Opus]
    player[Player] <-- WebNowPlaying --> bridge[Player bridge]
    smtc[Windows media controls] --> router[Media router]
    bridge --> router
    window[One window] --> video[FFmpeg: H.264]
    audio --> server[Web server on 127.0.0.1]
    router <--> server
    video --> server
    server --> input[Mouse and keyboard, only in that window]
    panel[Settings panel on 127.0.0.1, never exposed]
  end
  subgraph Tailnet [Your Tailscale network]
    serve[tailscale serve, HTTPS]
  end
  subgraph Phone [Android phone]
    pwa[PWA: audio, controls, remote view]
  end
  server <--> serve <--> pwa
```

[docs/HOW-IT-WORKS.md](docs/HOW-IT-WORKS.md) explains every piece in plain words, and
[docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) has the details.

## Data use

| Quality | Format | Per hour |
|---|---|---|
| Maximum quality | FLAC, lossless | about 300–450 MB |
| High | Opus 192 kbps | about 85 MB |
| Saver | Opus 96 kbps | about 45 MB |

The remote view only uses data while it is open and the window changes. Its quality is chosen in the view: Maximum, High
(up to 1600 pixels wide, 4 Mbps at most) or Saver (1280, 1.5 Mbps).

## Security

- Nothing is exposed to the internet. The server only listens on `127.0.0.1`, and `tailscale serve` publishes it **inside your
  tailnet**, with HTTPS. The public variant of Tailscale (Funnel) is never used.
- Every request needs the token of a paired phone: 256 random bits in an `HttpOnly`, `Secure`, `SameSite=Strict` cookie. The
  PC only keeps its hash, and you can remove a phone at any time.
- Pairing uses a one-time QR (10 minutes) or a 6-digit code (5 minutes, limited attempts).
- The settings panel has its own port, which is never published, and its own token.
- The remote view only sends input to the window being shown. Everything else is ignored.

The full model is in [docs/SECURITY.md](docs/SECURITY.md).

## Undoing everything

In the settings panel, **Undo setup** removes the start with Windows, the Tailscale route Earshot created and the paired phones,
and restores the audio output. To remove the rest by hand:

| What | How |
|---|---|
| Earshot | Quit it from the tray and delete `%LOCALAPPDATA%\Earshot`, `%APPDATA%\Earshot` and the shortcut in the Start menu |
| Virtual audio cable | Run the installer of [VB-CABLE](https://vb-audio.com/Cable/) again as administrator and choose *Remove Driver*, then restart |
| Tailscale | Settings → Apps → Tailscale → Uninstall |
| FFmpeg | It is inside of `%LOCALAPPDATA%\Earshot`, unless you already had it |

## Control it from Claude (MCP)

With Earshot running, `Earshot.exe mcp` is an MCP server that can say what is playing and control it:

```powershell
claude mcp add earshot -- "$env:LOCALAPPDATA\Earshot\Earshot.exe" mcp
```

For Claude Desktop, add this to `claude_desktop_config.json`:

```json
{
  "mcpServers": {
    "earshot": { "command": "C:\\Users\\YOU\\AppData\\Local\\Earshot\\Earshot.exe", "args": ["mcp"] }
  }
}
```

Tools: `get_status`, `play`, `pause`, `toggle_play_pause`, `next_track`, `previous_track`, `list_media_sessions` and
`select_media_session`.

## Development

```powershell
scripts/setup-dev.ps1      # installs what is missing (.NET 10, Node, Git, FFmpeg, Tailscale, audio cable)
scripts/build.ps1 -Test    # builds everything and runs the unit and integration tests
npm run e2e --prefix web   # end to end tests with a real browser and the real host
scripts/dev.ps1            # runs the host without touching anything on the PC
scripts/publish.ps1        # artifacts/publish/Earshot.exe, with a smoke test
```

The host is C# on .NET 10 (`host/`), the phone app and the panel are Svelte 5 and TypeScript (`web/`). Design decisions, with what
was tried and measured, are in [docs/DECISIONS.md](docs/DECISIONS.md). What has to be checked by hand with a phone is in
[docs/TESTING.md](docs/TESTING.md), and the protocol for players in [docs/PLAYER-BRIDGE.md](docs/PLAYER-BRIDGE.md).

## License

[MIT](LICENSE). Earshot does not include or redistribute FFmpeg, Tailscale or VB-CABLE: the assistant installs them from their
official sources. The fonts (Anybody, Fraunces, Hanken Grotesk and Martian Mono) are under the SIL Open Font License.
