# Player bridge

Earshot runs a small WebSocket server that speaks the classic **WebNowPlaying** protocol (library revision `1`). Any
player that already has a WebNowPlaying integration can connect to it, and Earshot then gets things the Windows media
controls do not offer: likes, volume, and the position of the track.

The [Earshot extension for Spicetify](https://github.com/davidxx04/earshot-spicetify) speaks all of it, the library included.

This document describes the exact strings used. It was written from the source of a real integration. Where that
integration behaves in an unexpected way, the note says what Earshot does about it.

## Connection

| | |
|---|---|
| Who listens | Earshot, on `127.0.0.1:8974` (configurable, never exposed to the network) |
| Who connects | The player, to `ws://localhost:8974` (path `/`, no subprotocol) |
| Frames | One text frame per message |
| Several players | Allowed. The last one that *started* playing is in charge |

### Handshake

Earshot must speak first, right after the socket opens, and within one second:

```
ADAPTER_VERSION <adapter version>;WNPRLIB_REVISION 1
```

The player splits on `;` and then on a space, so the second half must be exactly `WNPRLIB_REVISION 1`. If this message
does not arrive in one second, the player falls back to a legacy dialect that Earshot does not implement.

### Reconnection

The player reconnects on its own when the socket closes. Integrations document one attempt per second for 30 seconds
and then exponential backoff up to a minute, but some of them retry with no delay at all. Earshot accepts connections at
any rate and limits how many it keeps open (16).

## Player → Earshot

Format: `KEY value`. The key ends at the first space, the rest of the message is the value (which may be empty or contain
spaces). The player checks for changes every **500 ms** and after each command, and only sends the keys that changed. All
of them are sent after connecting.

| Message | Value | Notes |
|---|---|---|
| `PLAYER` | Display name of the player | |
| `STATE` | `PLAYING`, `PAUSED`, `STOPPED` | |
| `TITLE` | Text | Empty until the first track change or play/pause after the player starts |
| `ARTIST` | Text | Several artists come joined with `, ` |
| `ALBUM` | Text | |
| `COVER` | URL, or empty | Earshot downloads it itself, the phone never does |
| `DURATION` | `m:ss` or `h:mm:ss` | |
| `POSITION` | `m:ss` or `h:mm:ss` | One-second resolution |
| `VOLUME` | `0`–`100` | |
| `RATING` | `0` = not liked, `5` = liked (players with stars may send 1–5) | Earshot treats `>= 3` as liked |
| `REPEAT` | `NONE`, `ONE`, `ALL` | |
| `SHUFFLE` | `true`, `false` | |
| `ERROR` | Text | Logged only |
| `ERRORDEBUG` | Text | Logged only |

Unknown keys are ignored. `RATING`, `REPEAT` and `SHUFFLE` are only refreshed by some integrations on a track change or
on play/pause, so they can be stale if the user changes them inside the player. Earshot always shows what the player
last reported.

## Earshot → Player

Format: `COMMAND` or `COMMAND data`.

| Command | Data | Effect |
|---|---|---|
| `TOGGLE_PLAYING` | – | Play or pause |
| `NEXT` | – | Next track |
| `PREVIOUS` | – | Previous track |
| `SET_POSITION` | `<seconds>:<fraction>` | Seek. The player uses the **fraction** (0–1, `.` or `,` as separator). Example: `SET_POSITION 34:0.1008902` |
| `SET_VOLUME` | `0`–`100` | Volume of the player itself |
| `TOGGLE_REPEAT` | – | Cycles `NONE` → `ALL` → `ONE` → `NONE` |
| `TOGGLE_SHUFFLE` | – | Toggles shuffle |
| `TOGGLE_THUMBS_UP` | – | Toggles the like |
| `SET_RATING` | `0`–`5` | `>= 3` likes the track, `< 3` removes the like. Does nothing if it is already in that state |

There is no separate "play" and "pause": Earshot sends `TOGGLE_PLAYING` only when the reported state differs from the
wanted one, so `pause` never starts a paused player.

Earshot sends `TOGGLE_THUMBS_UP` for likes, which is what every integration implements. The player answers with an
optimistic `RATING` right away.

## Library (an Earshot extension)

A player may also let the phone browse its library: its lists, the songs of each, and a search. This is not part of
WebNowPlaying. A player that can do it sends `LIBRARY 1` after the handshake (`LIBRARY 0`, or nothing, means it cannot).

Earshot asks with `LIBRARY_ASK <json>` and the player answers with `LIBRARY_RESULT <json>`, with the same `id`. An answer
can be up to 1 MB, and only a player that sent `LIBRARY 1` may send one: any other message over 8 KB still closes the
connection. If there is no answer in 15 s, the phone is told that the player did not answer.

| `op` | Asks with | Answer |
|---|---|---|
| `lists` | – | `{"items": [{"id", "name", "image", "count", "editable"}]}`. The liked songs first, if the player has them. `editable`: songs can be added to it |
| `tracks` | `list`, `offset`, `limit` (at most 100) | `{"name", "image", "total", "items": [song]}` |
| `search` | `query` (at most 200 characters), `limit` | `{"items": [song]}` |
| `play` | `list` and/or `track` | `{}`. A list alone plays from its start; a song with its list plays it inside the list; a song alone plays it alone |
| `queue` | `track` | `{}`. Adds the song to the queue of the player |
| `like` | `track`, `liked` | `{"liked": true/false}`, what the song is now |
| `now` | – | `{"item": song}`, the song that sounds now, or `{"item": null}` |
| `add` | `list`, `track` | `{}`. Adds the song at the end of the list |

A song is `{"id", "title", "artist", "album", "image", "duration", "liked"}` (`duration` in seconds, `liked` may be
missing). Ids are opaque texts of up to 300 characters, and Earshot gives them back as they came. A player that cannot do
something answers `{"id", "error": "text"}`; the text is logged and the phone says that it could not be done.

Example:

```
→ LIBRARY_ASK {"id":"7","op":"tracks","list":"list:1","offset":0,"limit":100}
← LIBRARY_RESULT {"id":"7","name":"Road Trip","image":"https://...","total":3,"items":[...]}
```

Pictures follow the rules of covers: the phone gets a key and Earshot downloads the picture, and only pictures that a
player named can be asked for.

## Coverage

| Feature | State | Command |
|---|---|---|
| Like | `RATING` | `TOGGLE_THUMBS_UP` / `SET_RATING` |
| Play / pause | `STATE` | `TOGGLE_PLAYING` |
| Next / previous | – | `NEXT` / `PREVIOUS` |
| Seek | `POSITION`, `DURATION` | `SET_POSITION` |
| Shuffle | `SHUFFLE` | `TOGGLE_SHUFFLE` |
| Repeat | `REPEAT` | `TOGGLE_REPEAT` |
| Volume | `VOLUME` | `SET_VOLUME` |
| Lists, songs, search, queue | – | `LIBRARY_ASK` (extension) |

## Port already in use

Other programs use the same port for the same protocol. If `8974` is taken, Earshot logs a warning, shows it in the
settings panel, and keeps working with the Windows media controls only.

## Security notes

- The server only listens on loopback.
- It is a local, unauthenticated protocol by design: any program on the PC (and any web page open on the PC that connects
  to `ws://localhost`) can pretend to be a player. The worst it can do is show a fake title, because nothing received from
  a player is ever executed, texts are length-limited, and commands only travel towards the player. A fake player that
  says it has a library can show fake lists, and receive the ids of the songs the phone taps.
- Covers are fetched with strict rules (http/https only, public addresses only, image types only, size limit), so a fake
  player cannot use Earshot to reach other machines on the network.
- `bridge.allowedOrigins` in the config restricts which browser origins may connect, if you want to.
