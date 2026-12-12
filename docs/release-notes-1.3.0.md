Device-ID connections now work across networks.

## What changed

- **Relay added.** `relay/` is a Cloudflare Worker with one Durable Object per 9-digit device ID. The host joins its room when the listener starts; the viewer dials the same room when the ID is not on the local network. No port forward needed on the host.
- **TLS stays end to end.** The relay moves opaque WebSocket frames and never terminates the session TLS. Screen data, passwords, and files stay encrypted between the two devices; the relay sees ciphertext.
- **Same authorization.** Temporary/security password, consent prompt, visible indicator, session stop, and the audit log all work exactly as before.
- **Pin after first session.** The viewer stores the host certificate thumbprint on the first successful connection and pins later relay connections to it.
- **Settings › Network** has a relay toggle and worker URL. Both devices use the same URL.

## Upgrading

1. Install `DeskPartner_Setup_v1.3.0_x64.exe` (per-user, no admin prompt).
2. Settings › Network: paste the relay URL and tick **Allow connections through the relay**.
3. Both devices: the same relay URL. Only the host needs the toggle on for hosting; the viewer needs it on to dial by ID.

## Deploying the relay yourself

```powershell
cd relay
npx wrangler login
npx wrangler deploy
```

The deploy prints the worker URL to paste into Settings.

## Limits

- The relay maps device IDs to rooms, not to identities. First contact with a stranger's ID is still trust-on-first-use; the password and consent dialog remain the authorization.
- Free Workers plan is fine for occasional use; heavy screen streaming can hit daily limits.
- Without the relay configured, internet sessions still require a port forward or VPN.
