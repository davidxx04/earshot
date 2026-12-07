# Resuming the WebRTC version (parked)

**Status on 2026-12-07: parked.** The owner chose the Tailscale version (`main`): it is more comfortable for him, and WebRTC on
mobile data needs a TURN relay, a server that costs money past its free tier if many people use it. Everything built for WebRTC is
on this branch. Read this file first, then `CONTEXT.md` (private) and `CLAUDE.md`. The brand rule applies here too.

## What is on this branch

- `webrtc` = `0f1dac3` (M11, also on `main`) + M12 (`c3e8307` … `41c55b2`) + `bd2993e` + this file.
- `bd2993e` carries the same changes as `bae7b04` on `main` (AutoLevel, hiding the 16 channel cable, bridge port probe). Only its
  phone texts without Tailscale and the settings page without the remote access section are P2P specific.
- How it works and why: `docs/DECISIONS.md` (M12 and "After the first real tests"), `docs/HOW-IT-WORKS.md`, `PROGRESS.md` (M12).
- Main pieces:
  - `signal/`: Cloudflare Worker that serves the phone app (`web/dist`), introduces phones to their PC (`/signal/*`, a Durable
    Object per PC) and hands out ICE servers (`/ice`, TURN when it has a key).
  - `host/src/Earshot.Host/Peers/`: `SignalingClient`, `PeerGateway` (default server URL in `DefaultServer`), `PeerTunnel`, `TunnelChannel`.
  - `web/src/lib/tunnel/`: the phone side.
  - `FirewallStep` in `host/src/Earshot.Host/Setup/SetupSteps.cs` (UDP rule for the program, needs administrator).
  - `Product.cs`: "Earshot P2P", ports 47831 and 47832, so it installs next to the Tailscale one.

## What was tried by hand (2026-12-07, Android phone)

- **Wifi:** paired with the QR, connected directly (log: `connected (direct)`), audio played.
- **Mobile data: did not connect.** The phone went silent when it left the wifi and never came back. No TURN key was set, so only
  direct pairs (STUN) were possible, which carrier NAT usually blocks. This is the expected failure, not a bug found in the code.
- TURN was never tried.

## What was turned off on 2026-12-07

- Cloudflare: the Worker `earshot` (`earshot.davinson-webs.workers.dev`) was deleted. It never had secrets.
- This PC: Earshot P2P was stopped, and its start with Windows (Run key value `Earshot P2P`), desktop shortcut, firewall rule
  `Earshot P2P` and folders `%LOCALAPPDATA%\Earshot P2P` and `%APPDATA%\Earshot P2P` were removed.
- Phone: the owner removes the "Earshot P2P" app.

## To resume

1. Bring the branch up to date: `git rebase main` (or merge `main` into it). Where `bd2993e` clashes with `bae7b04`, keep `main`
   and reapply only the P2P parts named above. Then run the tests suite by suite (see `CLAUDE.md`; the e2e tests start `wrangler dev`).
2. Deploy the Worker: `npm run build --prefix web`, then in `signal/`: `npx wrangler login` if needed, `npx wrangler deploy`.
   If the URL changes, update `PeerGateway.DefaultServer`.
3. **TURN, for mobile data.** Ask the owner first: it can cost money. Cloudflare dashboard → Realtime → TURN Server → Create, then
   in `signal/`: `npx wrangler secret put TURN_KEY_ID` and `npx wrangler secret put TURN_KEY_TOKEN`. Price (checked 2026-12-07):
   the first 1,000 GB a month are free (shared with the SFU), then $0.05 per GB sent from Cloudflare to the clients. Rough use
   through the relay: Maximum audio 0.45 GB/h, High 0.1 GB/h, Saver 0.05 GB/h, remote view about 1 GB/h.
4. If many people use it, ideas to keep the relay cheap: Saver quality while relayed, a monthly quota per PC, an own `coturn` on
   a cheap VPS, a key brought by each user, or a paid tier.
5. Try it: `scripts/publish.ps1`, open `artifacts\publish\Earshot.exe`. It copies itself to `%LOCALAPPDATA%\Earshot P2P`;
   *Prepare this PC* → Continue (the firewall step asks for administrator rights). Pair with the QR, try wifi and mobile data.
6. If it wins over Tailscale: remove the Tailscale code, set `Product.cs` and the manifest back to "Earshot" with ports 47821 and
   47822, merge into `main`. Push and publish only when the owner asks.
