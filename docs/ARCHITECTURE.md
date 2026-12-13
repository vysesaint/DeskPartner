# DeskPartner Ã¢â‚¬â€ Architecture

## Shape

```
DeskPartner.exe (WPF, .NET 8)
Ã¢â€Å“Ã¢â€â‚¬ App / MainWindow            single-instance shell, sidebar navigation, toasts
Ã¢â€Å“Ã¢â€â‚¬ Views
Ã¢â€â€š   Ã¢â€Å“Ã¢â€â‚¬ RemoteControlView      device ID, temporary password, connect panel
Ã¢â€â€š   Ã¢â€Å“Ã¢â€â‚¬ DeviceListView         recent and saved devices, search
Ã¢â€â€š   Ã¢â€Å“Ã¢â€â‚¬ SettingsView           General / Display / Keyboard & Mouse / Security / Network
Ã¢â€â€š   Ã¢â€Å“Ã¢â€â‚¬ ScreenMgtView          monitor list, live capture preview
Ã¢â€â€š   Ã¢â€Å“Ã¢â€â‚¬ AgentView              local connection diagnostics ("DeskPartner AI")
Ã¢â€â€š   Ã¢â€Å“Ã¢â€â‚¬ SessionWindow          remote screen, toolbar, file panel, input forwarding
Ã¢â€â€š   Ã¢â€Å“Ã¢â€â‚¬ ConsentWindow          Allow / Deny prompt (30 s auto-deny)
Ã¢â€â€š   Ã¢â€Å“Ã¢â€â‚¬ PasswordDialog         password entry, optional remember
Ã¢â€â€š   Ã¢â€â€Ã¢â€â‚¬ AboutWindow
Ã¢â€Å“Ã¢â€â‚¬ Services
Ã¢â€â€š   Ã¢â€Å“Ã¢â€â‚¬ HostService            TLS listener, authentication, consent, capture, sessions
Ã¢â€â€š   Ã¢â€Å“Ã¢â€â‚¬ ViewerClient           TLS client, frame/clipboard/file/input transport
Ã¢â€â€š   Ã¢â€Å“Ã¢â€â‚¬ DiscoveryService       UDP 7421 announce + listen, peer list
Ã¢â€â€š   Ã¢â€Å“Ã¢â€â‚¬ ScreenCapture          monitor enumeration, GDI capture, JPEG encode, cursor
Ã¢â€â€š   Ã¢â€Å“Ã¢â€â‚¬ InputInjector          SendInput mouse/keyboard
Ã¢â€â€š   Ã¢â€Å“Ã¢â€â‚¬ CertificateService     self-signed certificate creation, load, pin matching
Ã¢â€â€š   Ã¢â€Å“Ã¢â€â‚¬ PasswordHasher         PBKDF2-SHA256 security password
Ã¢â€â€š   Ã¢â€Å“Ã¢â€â‚¬ SecretBox              DPAPI protection for saved passwords
Ã¢â€â€š   Ã¢â€Å“Ã¢â€â‚¬ AppState               persisted settings and devices (state.json)
Ã¢â€â€š   Ã¢â€Å“Ã¢â€â‚¬ VersionGate            release manifest, update banner, publisher lock
Ã¢â€â€š   Ã¢â€â€Ã¢â€â‚¬ AuditLog               append-only JSON-lines audit trail
Ã¢â€â€Ã¢â€â‚¬ Protocol
    Ã¢â€â€Ã¢â€â‚¬ Frames                message ids, framing, buffer helpers
```

## Wire protocol

Framing: `[1 byte type][4 bytes big-endian length][payload]`.

Handshake:

1. TLS handshake. Server certificate is a self-signed 2048-bit RSA certificate valid 10 years, stored as `%LOCALAPPDATA%\DeskPartner\identity.pfx` protected with DPAPI. TLS 1.2 and 1.3 are accepted.
2. Client sends `Hello` with protocol version, machine name, and wanted mode (control or files).
3. Server replies `HelloAck` with protocol version, device name, device ID, host certificate thumbprint, and session capabilities.
4. Client sends `Auth` with the password.
5. Server verifies against the temporary password (constant-time compare) or the PBKDF2 security hash, optionally also against the Windows account via `LogonUser`.
6. Server raises the consent dialog: client name, address, requested mode. Allow / Deny with 30 second timeout.
7. Server sends `AuthResult` (ok + message). On success: `SessionInfo`, `Monitors`, then captures frames.

Message groups:

| Range | Messages |
|---|---|
| `0x01Ã¢â‚¬â€œ0x05` | Hello, HelloAck, Auth, AuthResult, SessionInfo |
| `0x10-0x16` | Frame, Monitors, SelectMonitor, Quality, RequestKey, Patch, Media |
| `0x20Ã¢â‚¬â€œ0x22` | Mouse, Key, Wheel |
| `0x30` | Clipboard (UTF-8 text) |
| `0x40Ã¢â‚¬â€œ0x48` | FileListReq/Res, FileGetReq/Res, FilePutReq/Res, FileChunk, FileEnd, FileErr |
| `0x50Ã¢â‚¬â€œ0x51` | Ping, Pong |
| `0x60Ã¢â‚¬â€œ0x61` | Disconnect, Control (session control) |

Screen frames carry a 12-byte header (width, height, monitor index) followed by a JPEG image. A viewer that sends `Media(1)` also accepts `Patch` messages: a 20-byte header (frame width, height, patch x, patch y, patch width; the patch height comes from the JPEG) followed by the JPEG of the changed rectangle. The first frame of a session, every monitor change, and every geometry change are full frames; between them the host sends only changed regions. If a frame exceeds 8 MB it is skipped rather than truncated.

Mouse events carry a kind byte plus normalized coordinates in 0Ã¢â‚¬â€œ10000 space so the viewer does not need the host's pixel dimensions. Keys are virtual-key codes with a down flag; the host maps them with `SendInput`.

File download is a request/stream: `FileGetReq(id, path)` Ã¢â€ â€™ `FileGetRes(id, ok, size, name)` Ã¢â€ â€™ `FileChunk(id, bytes)`Ã¢â‚¬Â¦ Ã¢â€ â€™ `FileEnd(id, ok, message)`. Upload mirrors it. Chunks are capped at 64 KiB.

## Security model

- **Transport.** TLS on every socket, no plaintext fallback. The server certificate is pinned by SHA-1 thumbprint for peers learned from discovery; manual connections show and store the thumbprint.
- **Authentication.** Temporary password rotates after each successful session when enabled; security password is PBKDF2-SHA256, 120 000 iterations, 16-byte salt, 32-byte hash. Comparison uses `CryptographicOperations.FixedTimeEquals`.
- **Consent.** No session starts without an explicit Allow on the controlled machine. A missing response denies automatically after 30 seconds. Deny and timeout are audited.
- **Visibility.** The main window shows the active session with its Stop control while any session is active. Stop terminates capture and closes the socket immediately.
- **Audit.** JSON-lines at `%LOCALAPPDATA%\DeskPartner\audit.log`: app start/exit, host start/stop, consent allow/deny, auth ok/fail/rejected, session open/stop/close, password rotation. The Security page opens it directly.
- **Saved passwords.** Optional, per device, encrypted with Windows DPAPI (`CurrentUser` scope) and stored base64 in `state.json`.
- **No elevation.** The app runs as the current user; no service, no driver, no UAC prompt.

## Relay transport

When the relay is configured, the host joins a WebSocket room named by its
9-digit device ID at app start and after each session; the viewer dials the
same room when a 9-digit ID is not on the local network. `WebSocketStream`
turns the socket into a byte `Stream`, so the existing `SslStream` handshake
and protocol run unchanged and the relay only ever carries TLS ciphertext.

- `relay/worker.js` (Cloudflare Worker + `Room` Durable Object) pairs one host
  with one viewer, buffers up to 1 MB of viewer bytes until the host joins,
  closes a host-less room after 15 s, and tears the pair down when either side
  leaves.
- The host re-enters its room on a 2 s backoff after a session ends or the
  socket drops; the listener keeps running in parallel.
- The first relayed session is trust-on-first-use: `DeviceRecord.Thumbprint`
  stores the verified certificate and later relay connections pin it. A host
  that reinstalls generates a new certificate; the device record must be
  cleared to re-pair.

## Screen streaming

- Capture runs on a dedicated task per session. Desktop Duplication (DXGI) is
  tried first: the desktop is copied GPU-side into a staging texture and mapped
  once per frame, which removes the 20-30 ms GDI screen readback. The mapped
  frame is diffed at native resolution and only the changed rectangle is scaled
  and encoded. When duplication is unavailable (RDP session, rotated output,
  driver refusal, another duplicator) the pipeline opens the GDI path instead:
  the monitor is copied into a persistent 24-bit DIB (`StretchBlt` when the
  requested width is smaller than the display, `BitBlt` otherwise) and the
  cursor is drawn into the same surface. A failed DXGI open is retried every
  minute; a backend change forces a full frame because the diff baselines are
  separate.
- The frame is diffed against the previous surface 8 bytes at a time. The
  changed bounding box becomes the patch; a patch covering more than 45% of the
  frame is promoted to a full frame.
- Encoding is JPEG at the configured quality, cropped to the patch with a
  persistent bitmap, so idle desktops cost one compare and nothing else.
- Pacing uses a due timestamp: work that overruns the interval runs straight on,
  work that finishes early sleeps only the remainder. The frame-rate setting is
  a ceiling, not a sleep floor.
- Adaptation watches send time; when the link is slow it lowers JPEG quality
  first, then width in steps, restoring both when the pipe catches up. Any
  width change forces a full frame so patch coordinates stay valid.
- The viewer composites patches into one `WriteableBitmap` on an ordered worker;
  the UI thread applies `WritePixels` for the changed rectangle only.

## Threading and lifecycle

- `HostService` accepts on a background task; each connection runs an async handshake, then a capture loop (default 60 fps target, configurable 5-60) plus a read loop for inbound messages. Capture is paced against a due time, so a slow frame does not add a whole extra interval of sleep.
- `ViewerClient` owns one socket, a send lock, a read loop, and a 3 s ping / timeout watchdog. Frames and patches are decoded on one ordered background worker and applied to a single `WriteableBitmap`; the UI thread only writes pixels, so nothing is dropped or reordered.
- File puts are handled by a dedicated task reading chunks until `FileEnd` or size met.
- Teardown order on stop: cancel token, stop capture, close socket, dispose certificate stream, clear sessions, write audit entry.
- Single instance is enforced with a named mutex `Local\DeskPartner.SingleInstance`.

## Release control

`VersionGate` fetches `version.json` from the publisher feed (raw GitHub) shortly
after launch and every six hours. Fields: `latest`, `min`, `locked`, `lockBelow`,
`url`, `message`. A manifest is cached at `%LOCALAPPDATA%\DeskPartner\version.cache.json`
and reapplied on every start, so a retirement is enforced offline.

Evaluation:

| Rule | Effect |
|---|---|
| `current < min` | Lock |
| `locked && current < lockBelow` | Lock |
| `current < latest` | Non-blocking update banner |
| otherwise | Normal operation |

On lock, the main window is covered by a lock card and `HostService.Stop()` is
called, ending any remote session and refusing new connections. **Check again**
re-fetches; a manifest that permits the build hides the card and restarts the
listener. Every transition is audited (`version.check`, `version.locked`,
`version.unlocked`, `version.offline`).

Lock is advisory enforcement, not DRM: the source is public, so the mechanism
is for honest deployment control and forced upgrades, not hostile users.

## Distribution

`installer/DeskPartner.iss` (Inno Setup 6) packages the published single-file
executable into a per-user installer at
`%LOCALAPPDATA%\Programs\DeskPartner`, with Start Menu and optional desktop
shortcuts, an uninstall entry, and an optional `HKCU\...\Run` startup task.
`docs/RELEASES.md` documents the manifest workflow.

## Persistence

`%LOCALAPPDATA%\DeskPartner\state.json` holds settings (device ID, name, password material, auth mode, ports, quality, feature toggles), saved devices, and recent IDs. Writes are atomic (temp file + replace). The certificate is `identity.pfx`; downloads default to `Downloads\`; logs to `Logs\`.

## Deliberate exclusions

Cloud relay, account service, mobile/web clients, virtual display driver, virtual audio, camera redirection, remote wake, and unattended access without a logged-in user. The UI labels these as out of scope instead of simulating them.
