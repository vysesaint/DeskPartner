# DeskPartner relay

A Cloudflare Worker plus one Durable Object per device ID. The relay moves
opaque WebSocket frames between the host and the viewer; TLS still terminates
inside both devices, so the operator never sees screen data, passwords, or
files in plaintext.

Rooms are the 9-digit device ID:

```
wss://<worker>/room/107643798?role=host
wss://<worker>/room/107643798?role=view
```

One host and one viewer per room. A viewer that arrives before the host is
buffered up to 1 MB (enough for the TLS ClientHello) or closed with 1013.

## Deploy

```powershell
cd relay
npx wrangler login
npx wrangler deploy
```

The first deploy prints the URL. This project's worker is live at
`https://deskpartner-relay.deskpartner.workers.dev` (workers.dev subdomain
`deskpartner`, worker name `deskpartner-relay`).

## Enable in the app

Settings › Network › Across the internet:

1. Paste the worker URL (`https://deskpartner-relay.<subdomain>.workers.dev`,
   `wss://` also accepted).
2. Tick **Allow connections through the relay**.

Both devices need the same relay URL. The host joins its room when the
listener starts; the viewer dials the room when a 9-digit ID is not found on
the local network.

## Limits

- Free Workers plan is enough for light use; screen streaming is bandwidth-heavy,
  so a busy session can hit daily limits. Watch usage in the Cloudflare dashboard.
- The relay cannot vouch for a device. First contact with a stranger's ID still
  trusts that the ID belongs to the person who gave it to you; the temporary
  password and the consent dialog remain the real authorization.
- No offline queue: if the host is not in the room, the viewer waits or fails.
