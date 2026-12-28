# Testing

## Automatic

```powershell
scripts/build.ps1 -Test        # unit and integration tests of the host and the web
npm run e2e --prefix web       # real browser, real host in safe mode
scripts/publish.ps1            # single exe and its smoke test
scripts/check-forbidden-words.ps1
```

The end to end tests of the remote view move the mouse and write for a couple of minutes, always inside of a test window. Do not use the
PC meanwhile: moving that window, or the mouse over it, makes them fail.

## By hand

These need a person, a phone, or changes on the system that the tests never make. Tick them on a real PC.

### Installation
- [ ] `Earshot.exe` from the downloads folder: the assistant opens by itself.
- [ ] **Continue** copies the program, downloads FFmpeg and installs Tailscale and the cable, and the box says what to press at each prompt.
- [ ] The driver installs without its window (`-i -h`, which its author does not document): only the Windows prompts appear.
- [ ] If the driver asks for a restart, the assistant continues after it, from `%LOCALAPPDATA%\Earshot`. If the cable is still missing,
      doing the step again opens the window of the installer.
- [ ] Opening Earshot again from the Start menu shows the panel of the one that is running.
- [ ] After installing the cable, the default output **and the default microphone** are still the ones you had. If Windows changed
      the microphone, put it back in Settings → Sound.
- [ ] If Tailscale asks to enable Serve, its page opens by itself, and after accepting there the step ends without pressing anything.
- [ ] The first visit from the phone does not wait for the certificate (the assistant already got it).
- [ ] The page to connect a phone appears at the end.
- [ ] *Restart now* in the box restarts Windows, and the assistant is there after signing in.
- [ ] With an FFmpeg that was already on the PC (newer than the 6.1.1 of the tests): the three qualities and the remote view work.

### Pairing
- [ ] Before the PC is ready, *Connect a phone* shows no code, only *Continue*.
- [ ] Phone without Tailscale: the first code opens its page in the store. After signing in with the account shown, the panel goes on by itself.
- [ ] *Install* appears on the phone (it can take half a minute in Chrome) and leaves Earshot with the other apps, without pairing again.
- [ ] Scan the QR with the camera: the app opens already paired. Scanning it again does not pair another phone.
- [ ] The 6-digit code works, and expires after 5 minutes.
- [ ] The installed app opens without browser bars, with its icon.
- [ ] With the PC off: "Can't reach your PC", and *Try again* works when it is back.

### Audio
- [ ] The speakers of the PC go silent when the phone starts to listen, and come back 20 s after closing the app.
- [ ] The media app follows the change of output **while it is playing** (most do; some need to be restarted once).
- [ ] The default output is back after quitting Earshot from the tray, and after killing it in the Task Manager and opening it again.
- [ ] Maximum, High and Saver sound right, for 10 minutes each.
- [ ] The measured kbps and the buffer make sense (about 1 s in Opus, 1.5 s in FLAC).
- [ ] Pausing on the phone is silent at once. Playing again, the music comes back in about 1–2 s.
- [ ] High is chosen by default, on wifi and on mobile data, and another choice is kept after closing the app.

### In the street
- [ ] Going from wifi to mobile data: the sound comes back by itself, with the **screen off**, in a few seconds.
- [ ] Airplane mode for 10 s: it recovers. For 1 minute: the player pauses, and when the signal is back it resumes.
- [ ] If you paused it yourself, it does not resume.
- [ ] 1 hour with the screen off without stops.
- [ ] *Connection* in the quality sheet says *Direct* at home. On mobile data, compare it with `tailscale status` on the PC.
- [ ] Paused for 10 minutes with the screen off: the lock screen controls are still there, and play resumes at once.
- [ ] A phone call pauses the player. Play resumes it afterwards. Same with unplugged or disconnected headphones.
- [ ] Turn Tailscale off on the phone: within about 20 s the player asks *Is Tailscale on?*, and *How to fix it* opens the help.
      Turn it on again: the warning goes away. Same turning it off on the PC.
- [ ] Opening the app with Tailscale off: *Can’t reach your PC* → *How to fix it*, pictures included.

- [ ] A title too long for two lines slides and rests at each end; a short one stays still. Same for long credits.
- [ ] Close the media app on the PC: the player offers *Open …* with its name. It opens on the PC (also with the PC locked), and
      the player fills in by itself.
- [ ] The new logo on the home screen icon (also round, with a maskable launcher), the exe, the tray in its three colors and
      the screens without a cover.
- [ ] The tray opens the panel in a window of its own, without tabs or address bar, with the default browser if it is built
      on Chromium and with another one that is if not.
- [ ] Opening the panel from the tray twice works, and its old address from the history of the browser does not open it.
- [ ] The landing page served over http (`python -m http.server` in `site`; from disk the browser refuses the fonts): the
      opening plays once and ends with a wheel, a touch or a key; with reduced motion it does not play; the download button,
      the two pictures, what rises while scrolling, and the layout on a phone.

### Lock screen and headphones
- [ ] Cover, title, artist and progress. Play, pause, next, previous and seek.
- [ ] Pause and then play **from the lock screen**, several times: it plays every time.
- [ ] The buttons of the Bluetooth headphones.

### Player bridge
- [ ] With the integration enabled, the title and the cover arrive, and the heart appears.
- [ ] Like from the phone: it is liked in the player. Remove it: it is removed.
- [ ] Skip, seek, shuffle and repeat.
- [ ] Some integrations only refresh the like on a track change: like a track **on the PC** and see when the phone notices.
- [ ] With another WebNowPlaying program open, the panel says that the port is taken, and the rest works.
- [ ] Without the integration, the fallback works (no heart).
- [ ] With Spicetify and without the extension, the phone says "Using Spicetify? Add the Earshot extension…" and its link opens
      the page of the extension. The overview of the panel offers it: **Install** restarts the player, and *Spicetify extension*
      turns green with Playlists and Search on the phone.
- [ ] With the stock WebNowPlaying extension on, **Install** turns it off, and the phone still suggests the extension until then.

### Remote view
- [ ] Choose the media app: it comes to the front, sharp with zoom.
- [ ] A tap shows its result quickly. Compare High and Saver on mobile data, and Maximum on wifi.
- [ ] Double tap plays a track from a list. Long press opens its menu. Scroll and zoom feel natural.
- [ ] Search: tap the box, then the keyboard button; write (predictive text too), delete with the Backspace of the phone, Enter.
- [ ] With the display of the PC **off**: opening the view turns it on and the picture appears.
- [ ] With the 4K monitor connected at its own scale: taps land where they should, on both monitors.
- [ ] Unplug that monitor with the window on it: opening the view brings it to the laptop.
- [ ] Switch to another app on the phone for a minute and come back: the picture is there at once.
- [ ] On mobile data it uses less.
- [ ] Lock the PC (Win+L) with the view open: the phone explains it, and the sound goes on. Unlock it: the picture comes back.

### After a restart
- [ ] With an update of Windows waiting for a restart, the panel and the quality sheet say so.
- [ ] After a restart and signing in, Earshot is there without doing anything.

### Power
- [ ] The PC does not sleep with Earshot running. With the option off, it does.
- [ ] The display turns off by itself while only listening.

### Undo
- [ ] **Undo setup**: no start with Windows, `tailscale serve status` has no route of Earshot (and keeps the others), no phones, and the
      output is the usual one.

### MCP
- [ ] `claude mcp add earshot -- "<path>\Earshot.exe" mcp`, then ask "what is playing?" and "next track".
