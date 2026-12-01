# Earshot

**Hear your PC from your phone, wherever you are.** Earshot streams whatever your Windows PC is playing to your Android phone,
lets you control the player (play, skip, like, volume...), and opens a remote view of any window when you need it.

It works with any app, because it captures the audio of the PC. No accounts, no VPN, no ads: your phone talks directly to your PC
over WebRTC, end to end encrypted. A small server only introduces them, and then steps aside.

<!-- Screenshots: docs/images/now-playing.png, docs/images/quality.png, docs/images/remote-view.png, docs/images/settings.png -->
| Now playing | Audio quality | Remote view | Settings panel |
|---|---|---|---|
| *(screenshot)* | *(screenshot)* | *(screenshot)* | *(screenshot)* |

## Features

- **Audio of the whole PC**, lossless (FLAC) or in Opus at 192 or 96 kbps. *Auto* uses lossless on wifi and Opus on mobile data.
- **Survives the street**: reconnects by itself when you go from wifi to mobile data, jumps back to live if it falls behind,
  and pauses the player if the connection is lost, so you do not miss the song.
- **Lock screen and headphone buttons**, with cover, title and progress.
- **Likes, shuffle, repeat, seek and volume** for any player with a WebNowPlaying integration, and the standard Windows
  media controls for everything else.
- **Silent speakers**: while you listen, the sound goes to a virtual audio cable. When you stop, your output comes back.
- **Remote view on demand**: see one window of the PC and use it with taps, double taps, long press, scroll, pinch zoom and the
  keyboard of the phone. Nothing runs until you open it, and nothing is sent while the window does not change.
- **An app on your phone without a store**: it is a PWA. English and Spanish.
- **Controllable from Claude** through MCP.

## Quick start

1. Download [Earshot.exe](https://github.com/davidxx04/earshot/releases/latest/download/Earshot.exe), open it and press **Continue**.
2. Do what the box of the panel says: accept the Windows prompts.
3. Restart if the audio driver asks for it (Earshot continues where it was).
4. Scan the code with the camera of the phone: it is connected. Press **Install**.
5. For likes: enable the WebNowPlaying integration of your player.

The program is not signed yet, so Windows may say that it does not know it: **More info → Run anyway**. From PowerShell, with the SHA-256
checked for you: `irm https://raw.githubusercontent.com/davidxx04/earshot/main/install.ps1 | iex`. To update, quit Earshot from the tray, open
the new one and press **Continue** in *Setup*.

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
  subgraph Worker [Cloudflare Worker]
    signal[The app, and the introductions]
  end
  subgraph Phone [Android phone]
    pwa[PWA: audio, controls, remote view]
  end
  server <-. introduction .-> signal <-. introduction .-> pwa
  server <-- WebRTC, direct --> pwa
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

- Nothing listens on the internet. The server only listens on `127.0.0.1`; phones reach it through a WebRTC connection that the
  PC accepts, encrypted end to end. The QR carries the key of the PC, and the phone refuses a PC that does not sign with it, so the
  server that introduces them can neither read nor pretend.
- Every request needs the token of a paired phone: 256 random bits. The PC only keeps its hash, and you can remove a phone at any
  time.
- Pairing uses a one-time QR (10 minutes).
- The settings panel has its own port, which is never published, and its own token.
- The remote view only sends input to the window being shown. Everything else is ignored.

The full model is in [docs/SECURITY.md](docs/SECURITY.md).

## Undoing everything

In the settings panel, **Undo setup** removes the start with Windows and the paired phones, and restores the audio output. To remove the rest by hand:

| What | How |
|---|---|
| Earshot | Quit it from the tray and delete `%LOCALAPPDATA%\Earshot`, `%APPDATA%\Earshot` and the shortcut in the Start menu |
| Virtual audio cable | Run the installer of [VB-CABLE](https://vb-audio.com/Cable/) again as administrator and choose *Remove Driver*, then restart |
| Firewall rule | `netsh advfirewall firewall delete rule name="Earshot P2P"` as administrator |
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
official sources. The fonts (Sofia Sans and Martian Mono) are under the SIL Open Font License.
