# DeskPartner 1.3.6

Two session fixes: relay connections no longer go through the system HTTP proxy,
and a quiet desktop now sends a keepalive frame so the viewer never sits on a
stale picture.

## What changed

- **Relay bypasses the HTTP proxy.** The host and viewer WebSocket connections
  used the Windows system proxy, so a local proxy app (the `127.0.0.1:42987`
  kind) answered the tunnel with **502 "proxy tunnel request failed"** and the
  connect screen died after reconnecting. Relay sockets now connect directly.
  Direct LAN sessions were never affected and are unchanged.
- **Idle keepalive.** When the host has not sent anything for 3 seconds it sends
  one full frame instead of nothing. The viewer pill stops sitting at
  `idle · 0 KB/s` on a still desktop, a missed patch is repaired, and a session
  that reconnects always paints from a known full frame.
- **Cost.** An idle 1920x1080 desktop now costs roughly 30-50 KB/s instead of 0.

## Notes

- If the connect screen still reports an error, the text now comes from the
  actual socket, not a proxy: check the device ID, password, and that the other
  device shows the relay as joined.
- Everything else - TLS, consent, passwords, thumbprint pinning, file transfer,
  clipboard, tray behaviour, audit log, update manifest - is unchanged.
