# Progress

Working memory of the build. Every milestone is **DONE** (with evidence) or **BLOCKED** (with the reason).

## S. Machine setup: BLOCKED (partly done)

Checked at the start of the unattended session with `scripts/setup-dev.ps1 -CheckOnly`:

```
Already there:  .NET SDK 10.0.400, Node.js v24.15.0, Git 2.48.1
Missing:        FFmpeg, Tailscale, Virtual audio cable
```

- The goal said this phase was finished. It was not: the folder only had the private context file, and the tools above were missing.
- Done without touching the system: `scripts/setup-dev.ps1`, `docs/PLAYER-BRIDGE.md` (from the source of a real integration) and the private
  scripts and notes in `local/`.
- **Blocked:** installing FFmpeg, Tailscale and the cable, and enabling the player integration. Both need a person in front of the PC
  (permission prompts, a driver, a browser sign-in, restarting the media app).
- **Way forward used:** an FFmpeg binary from an npm package in `local/` (see DECISIONS.md), fakes for the cable, Tailscale and the player.

## M0. Base and spikes: in progress
