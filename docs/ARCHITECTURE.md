# DeskPartner — Architecture

## Shape

```
DeskPartner.exe (WPF, .NET 8)
├─ App / MainWindow            single-instance shell, sidebar navigation, toasts
├─ Views
│   ├─ RemoteControlView      device ID, temporary password, connect panel
│   ├─ DeviceListView         recent and saved devices, search
│   ├─ SettingsView           General / Display / Keyboard & Mouse / Security / Network
│   ├─ ScreenMgtView          monitor list, live capture preview
│   ├─ AgentView              local connection diagnostics ("DeskPartner AI")
│   ├─ SessionWindow          remote screen, toolbar, file panel, input forwarding
│   ├─ ConsentWindow          Allow / Deny prompt (30 s auto-deny)
│   ├─ IndicatorWindow        floating "session active" indicator with Stop
│   ├─ PasswordDialog         password entry, optional remember
│   └─ AboutWindow
├─ Services
│   ├─ HostService            TLS listener, authentication, consent, capture, sessions
│   ├─ ViewerClient           TLS client, frame/clipboard/file/input transport
│   ├─ DiscoveryService       UDP 7421 announce + listen, peer list
│   ├─ ScreenCapture          monitor enumeration, GDI capture, JPEG encode, cursor
│   ├─ InputInjector          SendInput mouse/keyboard
│   ├─ CertificateService     self-signed certificate creation, load, pin matching
│   ├─ PasswordHasher         PBKDF2-SHA256 security password
│   ├─ SecretBox              DPAPI protection for saved passwords
│   ├─ AppState               persisted settings and devices (state.json)
│   ├─ VersionGate            release manifest, update banner, publisher lock
│   └─ AuditLog               append-only JSON-lines audit trail
└─ Protocol
    └─ Frames                message ids, framing, buffer helpers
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
| `0x01–0x05` | Hello, HelloAck, Auth, AuthResult, SessionInfo |
| `0x10–0x14` | Frame, Monitors, SelectMonitor, Quality, RequestKey |
| `0x20–0x22` | Mouse, Key, Wheel |
| `0x30` | Clipboard (UTF-8 text) |
| `0x40–0x48` | FileListReq/Res, FileGetReq/Res, FilePutReq/Res, FileChunk, FileEnd, FileErr |
| `0x50–0x51` | Ping, Pong |
| `0x60–0x61` | Disconnect, Control (session control) |

Screen frames carry a 12-byte header (width, height, monitor index) followed by a JPEG image. If a frame exceeds 8 MB it is skipped rather than truncated.

Mouse events carry a kind byte plus normalized coordinates in 0–10000 space so the viewer does not need the host's pixel dimensions. Keys are virtual-key codes with a down flag; the host maps them with `SendInput`.

File download is a request/stream: `FileGetReq(id, path)` → `FileGetRes(id, ok, size, name)` → `FileChunk(id, bytes)`… → `FileEnd(id, ok, message)`. Upload mirrors it. Chunks are capped at 64 KiB.

## Security model

- **Transport.** TLS on every socket, no plaintext fallback. The server certificate is pinned by SHA-1 thumbprint for peers learned from discovery; manual connections show and store the thumbprint.
- **Authentication.** Temporary password rotates after each successful session when enabled; security password is PBKDF2-SHA256, 120 000 iterations, 16-byte salt, 32-byte hash. Comparison uses `CryptographicOperations.FixedTimeEquals`.
- **Consent.** No session starts without an explicit Allow on the controlled machine. A missing response denies automatically after 30 seconds. Deny and timeout are audited.
- **Visibility.** A topmost indicator with a Stop button exists while any session is active. Stop terminates capture and closes the socket immediately.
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

## Threading and lifecycle

- `HostService` accepts on a background task; each connection runs an async handshake, then a capture loop (default 24 fps, configurable 5–60) plus a read loop for inbound messages.
- `ViewerClient` owns one socket, a send lock, a read loop, and a 3 s ping / timeout watchdog. Frames are decoded on the UI dispatcher; older frames are dropped while rendering is busy.
- File puts are handled by a dedicated task reading chunks until `FileEnd` or size met.
- Teardown order on stop: cancel token, stop capture, close socket, dispose certificate stream, clear sessions, close indicator, write audit entry.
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
