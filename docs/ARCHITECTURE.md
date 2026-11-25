# Architecture

## Processes and ports

| Port | What | Who can reach it |
|---|---|---|
| 47821 | Phone app and its API | Loopback. `tailscale serve` is a proxy to it, inside the tailnet |
| 47822 | Settings panel and its API (also used by MCP) | Loopback only, with a token |
| 8974 | Player bridge (WebNowPlaying) | Loopback only |

`Earshot.exe` is one process, plus one FFmpeg for each audio quality in use and one while the remote view is open. FFmpeg processes
belong to a Windows job object, so they end with the host whatever happens. `Earshot.exe mcp` is a separate, short process that
talks to the running host through the admin port.

## Projects

| Project | Role |
|---|---|
| `Earshot.Core` | Pure logic on plain .NET: state machines, parsers, coordinates, auth, config. No Windows APIs |
| `Earshot.Host` | Windows and web: WASAPI, SMTC, capture, input, power, Kestrel, tray, MCP |
| `Earshot.Tests` | xUnit: Core with fake clocks, and the whole host in process with fakes |
| `Earshot.TestPlayer` | A player with a Windows media session, so the tests control their own |
| `Earshot.TestWindow` | The window that the remote view tests look at |
| `web` | `src/app` (phone), `src/admin` (panel), `src/lib` (shared, pure), two separate builds embedded in the exe |

## Threads

- The main thread belongs to the tray icon (WinForms).
- The three Kestrel servers run on the thread pool.
- Capture callbacks come from their own threads and never block: everything goes through bounded channels.
- `AudioHub` has one lock, `AudioLane` another, always taken in that order. Disposing a capture happens outside the locks because it
  waits for the capture thread.
- `PlaybackCoordinator` runs its actions one by one, because the output must change before the music resumes.

## Public API (port 47821)

Everything under `/api` needs the device cookie, except `/api/pair`. Anything that changes state, and the WebSockets, also need an
`Origin` equal to the host of the request.

| Endpoint | Use |
|---|---|
| `GET /health` | `{"status":"ok"}`. Open, says nothing else |
| `POST /api/pair` | `{token}` or `{code}`, plus `name`. Sets the cookie |
| `POST /api/unpair` | Forgets this phone |
| `GET /api/session` | Name of this phone |
| `GET /api/state` | Current state, once |
| `GET /api/ws?client=` | WebSocket. Host → phone: `state` and `ping`. Phone → host: `{"type":"listening","value":bool}` |
| `GET /api/stream?quality=max\|high\|saver&client=` | Endless fragmented MP4 |
| `GET /api/cover/{key}` | Image, by hash of its content |
| `POST /api/media/{command}` | `play`, `pause`, `toggle`, `next`, `previous`, `seek`, `volume`, `shuffle`, `repeat`, `like` (`{value}` for seek and volume) |
| `POST /api/media/select` | `{id}` of a Windows media session, or null to follow the current one |
| `GET /api/remote/windows`, `GET /api/remote/icon/{id}` | Windows that can be shown |
| `GET /api/remote/ws` | WebSocket of the remote view |

### Remote view protocol

Phone → host (JSON): `start {window, metered, jpeg}` first, then `tap`, `doubleTap`, `longPress {x, y}`, `scroll {x, y, dx, dy}`,
`text {text}`, `key {key}`, `ack {seq}`, `keyframe`, `network {metered}`, `pause`, `resume` and `stop`.
Coordinates go from 0 to 1 over the client area; `dx` and `dy` are fractions of its size.

Host → phone: JSON `started`, `config {codec, width, height}`, `locked {value}` and `closed {reason}`, and binary packets: 1 byte of kind (1 = H.264
Annex B, 2 = JPEG), 1 byte of flags (1 = key picture), 4 bytes with the number of the picture (little endian), and the picture.

## Admin API (port 47822)

Needs `Authorization: Bearer <token>`, with the token in `%APPDATA%\Earshot\admin-token`.

`GET /api/status`, `GET|PUT /api/config`, `GET /api/devices`, `DELETE /api/devices/{id}`, `POST /api/pairing/link`,
`POST /api/pairing/code`, `GET /api/pairing/tailscale`, `GET /api/windows`, `GET /api/log`, `GET /api/setup`, `POST /api/setup/{check|run|dry-run|finish|undo}`,
`POST /api/streaming/{pause|resume}`, `GET /api/media/sessions`, `POST /api/media/select`, `POST /api/media/{command}`.

## Files

| Path | What |
|---|---|
| `%APPDATA%\Earshot\config.json` | Settings and paired phones (hashes only) |
| `%APPDATA%\Earshot\admin-token` | Token of the settings panel |
| `%LOCALAPPDATA%\Earshot\logs` | One log per day, kept for a week |
| `%LOCALAPPDATA%\Earshot\Earshot.exe` | Where the assistant (or `install.ps1`) puts the program |
| `%LOCALAPPDATA%\Earshot\ffmpeg` | FFmpeg, if the PC had none |
