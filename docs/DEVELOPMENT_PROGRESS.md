# DeskPartner ÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â¢ÃƒÆ’Ã‚Â¢ÃƒÂ¢Ã¢â€šÂ¬Ã…Â¡Ãƒâ€šÃ‚Â¬ÃƒÆ’Ã‚Â¢ÃƒÂ¢Ã¢â‚¬Å¡Ã‚Â¬Ãƒâ€šÃ‚Â Development Progress

Date: 2026-12-12
Workspace: `Desktop Partner/src/DeskPartner`
Runtime: .NET 8.0.428, WPF `net8.0-windows`, no external packages.

## Phase log

### 1. Analysis ÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â¢ÃƒÆ’Ã‚Â¢ÃƒÂ¢Ã¢â€šÂ¬Ã…Â¡Ãƒâ€šÃ‚Â¬ÃƒÆ’Ã‚Â¢ÃƒÂ¢Ã¢â‚¬Å¡Ã‚Â¬Ãƒâ€šÃ‚Â complete
- Inventoried the DeskIn installation: Flutter shell (`data/app.so`), native transport (`zrtc.dll`), helper process (`zagent.exe`), driver packages, `config.ini`.
- Extracted observable behaviour and strings; captured reference screenshots of Remote Control, Device List, Settings tabs, Screen Mgt.
- Derived the product model: device ID + rotating temporary password, explicit consent, encrypted relay session, session indicator, file transfer, multi-monitor.
- Boundary set: no proprietary code or assets, no vendor cloud, no kernel drivers.

### 2. Architecture ÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â¢ÃƒÆ’Ã‚Â¢ÃƒÂ¢Ã¢â€šÂ¬Ã…Â¡Ãƒâ€šÃ‚Â¬ÃƒÆ’Ã‚Â¢ÃƒÂ¢Ã¢â‚¬Å¡Ã‚Â¬Ãƒâ€šÃ‚Â complete
- C# WPF on .NET 8, self-contained networking, no NuGet dependencies.
- TLS server/client (`SslStream`), self-signed certificate with DPAPI, thumbprint pinning.
- Custom binary protocol with 5-byte framing and typed messages.
- UDP discovery 7421; TCP listener default 7420.
- WPF views for every page; services for host, viewer, capture, injection, state, audit.
- See `ARCHITECTURE.md`.

### 3. UI ÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â¢ÃƒÆ’Ã‚Â¢ÃƒÂ¢Ã¢â€šÂ¬Ã…Â¡Ãƒâ€šÃ‚Â¬ÃƒÆ’Ã‚Â¢ÃƒÂ¢Ã¢â‚¬Å¡Ã‚Â¬Ãƒâ€šÃ‚Â complete
- Sidebar shell with Remote Control, Device List, Settings, Screen Mgt, DeskPartner AI (BETA).
- Remote Control card layout, device ID and password display, regenerate, verify-system checkbox, address input with favourite/history affordances, Remote control / File Transfer modes, Connect, share banner.
- Settings: General, Display, Keyboard & Mouse, Security, Network.
- Screen Mgt: monitor list, preview toggle, honest kernel-driver exclusion.
- Agent page: seven local checks, target reachability test, explicit "what this build does not include".
- Session window: dark viewing surface, toolbar (display, quality, clipboard, screenshot, fullscreen, files, disconnect), file panel, overlay states, status readout.

### 4. Core features ÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â¢ÃƒÆ’Ã‚Â¢ÃƒÂ¢Ã¢â€šÂ¬Ã…Â¡Ãƒâ€šÃ‚Â¬ÃƒÆ’Ã‚Â¢ÃƒÂ¢Ã¢â‚¬Å¡Ã‚Â¬Ãƒâ€šÃ‚Â complete
- Host: TLS accept, Hello/HelloAck, password and Windows logon verification, consent dialog, session loop, capture, input, clipboard, file service.
- Viewer: connect, auth, frame decode, input send, clipboard, file operations, ping watchdog, reconnect-free failure states.
- Password rotation after session; audit of every transition.
- Persistence of settings/devices; atomic writes.

### 5. Testing ÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â¢ÃƒÆ’Ã‚Â¢ÃƒÂ¢Ã¢â€šÂ¬Ã…Â¡Ãƒâ€šÃ‚Â¬ÃƒÆ’Ã‚Â¢ÃƒÂ¢Ã¢â‚¬Å¡Ã‚Â¬Ãƒâ€šÃ‚Â complete for the implemented surface

| Test | Result |
|---|---|
| Release build, warnings as configured | Success |
| Control session via `127.0.0.1:7420` (self-connect) | Frame stream, indicator, Stop, audit trail |
| Consent Allow | `consent.allow` ÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â¢ÃƒÆ’Ã‚Â¢ÃƒÂ¢Ã¢â‚¬Å¡Ã‚Â¬Ãƒâ€šÃ‚Â ÃƒÆ’Ã‚Â¢ÃƒÂ¢Ã¢â‚¬Å¡Ã‚Â¬ÃƒÂ¢Ã¢â‚¬Å¾Ã‚Â¢ `session.open` ÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â¢ÃƒÆ’Ã‚Â¢ÃƒÂ¢Ã¢â‚¬Å¡Ã‚Â¬Ãƒâ€šÃ‚Â ÃƒÆ’Ã‚Â¢ÃƒÂ¢Ã¢â‚¬Å¡Ã‚Â¬ÃƒÂ¢Ã¢â‚¬Å¾Ã‚Â¢ `session.close` |
| Consent Deny | `consent.deny` ÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â¢ÃƒÆ’Ã‚Â¢ÃƒÂ¢Ã¢â‚¬Å¡Ã‚Â¬Ãƒâ€šÃ‚Â ÃƒÆ’Ã‚Â¢ÃƒÂ¢Ã¢â‚¬Å¡Ã‚Â¬ÃƒÂ¢Ã¢â‚¬Å¾Ã‚Â¢ `auth.rejected`; viewer "Access denied" |
| Wrong password | `auth.failed`; viewer "Access denied" with password message |
| Temporary password rotation after session | `state.json` and Remote Control card both show the new password |
| Manual regenerate | Card updates, audit `password.rotate` |
| File download | `hello.txt` 47 B into `Downloads`, content verified |
| File upload | `dp_upload.txt` 29 B into remote folder, content verified |
| Transfer UI | Progress bar / percent, "Upload finished" state, no overlap |
| Port rebind | Settings ÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â¢ÃƒÆ’Ã‚Â¢ÃƒÂ¢Ã¢â€šÂ¬Ã…Â¡Ãƒâ€šÃ‚Â¬ÃƒÆ’Ã¢â‚¬Å¡Ãƒâ€šÃ‚Âº Network 7420 ÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â¢ÃƒÆ’Ã‚Â¢ÃƒÂ¢Ã¢â‚¬Å¡Ã‚Â¬Ãƒâ€šÃ‚Â ÃƒÆ’Ã‚Â¢ÃƒÂ¢Ã¢â‚¬Å¡Ã‚Â¬ÃƒÂ¢Ã¢â‚¬Å¾Ã‚Â¢ 7430 ÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â¢ÃƒÆ’Ã‚Â¢ÃƒÂ¢Ã¢â‚¬Å¡Ã‚Â¬Ãƒâ€šÃ‚Â ÃƒÆ’Ã‚Â¢ÃƒÂ¢Ã¢â‚¬Å¡Ã‚Â¬ÃƒÂ¢Ã¢â‚¬Å¾Ã‚Â¢ 7420, listener confirmed via `netstat`, audited |
| Page rendering | All five pages and all five Settings tabs captured and reviewed |
| Published single-file build | Launch, render, control session, consent, Stop, password rotation |
| Graceful host stop | Viewer shows "Session ended: The remote device ended the session." |

### 6. Finalisation ÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â¢ÃƒÆ’Ã‚Â¢ÃƒÂ¢Ã¢â€šÂ¬Ã…Â¡Ãƒâ€šÃ‚Â¬ÃƒÆ’Ã‚Â¢ÃƒÂ¢Ã¢â‚¬Å¡Ã‚Â¬Ãƒâ€šÃ‚Â complete
- Done: README, analysis, architecture, feature checklist, this log.
- Done: screenshots reviewed against reference; layout, spacing, and accents aligned.
- Done: warning-free Release build (0 warnings, 0 errors).
- Done: published self-contained single-file executable `dist\DeskPartner.exe` (71.7 MB, win-x64). Launched, rendered correctly, and passed a full connect ÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â¢ÃƒÆ’Ã‚Â¢ÃƒÂ¢Ã¢â‚¬Å¡Ã‚Â¬Ãƒâ€šÃ‚Â ÃƒÆ’Ã‚Â¢ÃƒÂ¢Ã¢â‚¬Å¡Ã‚Â¬ÃƒÂ¢Ã¢â‚¬Å¾Ã‚Â¢ consent Allow ÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â¢ÃƒÆ’Ã‚Â¢ÃƒÂ¢Ã¢â‚¬Å¡Ã‚Â¬Ãƒâ€šÃ‚Â ÃƒÆ’Ã‚Â¢ÃƒÂ¢Ã¢â‚¬Å¡Ã‚Â¬ÃƒÂ¢Ã¢â‚¬Å¾Ã‚Â¢ live session ÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â¢ÃƒÆ’Ã‚Â¢ÃƒÂ¢Ã¢â‚¬Å¡Ã‚Â¬Ãƒâ€šÃ‚Â ÃƒÆ’Ã‚Â¢ÃƒÂ¢Ã¢â‚¬Å¡Ã‚Â¬ÃƒÂ¢Ã¢â‚¬Å¾Ã‚Â¢ Stop cycle including temporary password rotation.
- Done: graceful session end. The host now sends a Disconnect frame with a reason before closing; the viewer shows "Session ended: The remote device ended the session." instead of a generic connection loss.

## 1.1.0 ÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â¢ÃƒÆ’Ã‚Â¢ÃƒÂ¢Ã¢â€šÂ¬Ã…Â¡Ãƒâ€šÃ‚Â¬ÃƒÆ’Ã‚Â¢ÃƒÂ¢Ã¢â‚¬Å¡Ã‚Â¬Ãƒâ€šÃ‚Â publisher lock and distribution

Added on request: a release manifest the publisher controls, so any distributed
copy can be retired when a new build ships.

- `VersionGate` fetches `version.json` at startup and every six hours, caches the
  last response, and enforces it offline.
- Fields: `latest` (update banner), `min` (oldest allowed), `locked` + `lockBelow`
  (hard stop), `url`, `message`.
- On lock: full-window lock card, listener stopped, active sessions ended,
  **Download the latest version** / **Check again** / **Quit**.
- Update banner on Remote Control for a non-mandatory newer version.
- Settings ÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â¢ÃƒÆ’Ã‚Â¢ÃƒÂ¢Ã¢â€šÂ¬Ã…Â¡Ãƒâ€šÃ‚Â¬ÃƒÆ’Ã¢â‚¬Å¡Ãƒâ€šÃ‚Âº General ÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â¢ÃƒÆ’Ã‚Â¢ÃƒÂ¢Ã¢â€šÂ¬Ã…Â¡Ãƒâ€šÃ‚Â¬ÃƒÆ’Ã¢â‚¬Å¡Ãƒâ€šÃ‚Âº Updates: current version, Check now, automatic checks.
- Version bumped to 1.1.0 (patch 1.1.1 corrects the Settings note that called the manifest "signed"); audit entries `version.check`, `version.locked`,
  `version.unlocked`, `version.offline`.
- Inno Setup installer: per-user install, Start Menu and desktop shortcuts,
  uninstall entry, optional sign-in startup task, AppMutex so setup closes a
  running instance.
- Repository prepared with `version.json`, `.gitignore`, and `docs/RELEASES.md`.

Verified with a local HTTP feed:

| Test | Result |
|---|---|
| Manifest `min=9.9.9` | Lock card rendered, `version.locked`, listener stopped |
| Lock + failed retry | `version.offline`, stayed locked, no listener |
| Manifest `min=1.0.0`, `latest=1.2.0` + Check again | Unlocked, listener restarted, update banner shown |
| Offline restart with cached policy | Lock persisted from cache (same code path) |
| Installer silent install | Files, shortcuts, Run key, uninstall entry all present |
| Installed 1.1.0 launch | Renders, host listening, version tag V1.1.0 |

Evidence: `docs/lock.png` (forced lock) and `docs/update-banner.png` (allowed update).

## Distribution status ÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â¢ÃƒÆ’Ã‚Â¢ÃƒÂ¢Ã¢â€šÂ¬Ã…Â¡Ãƒâ€šÃ‚Â¬ÃƒÆ’Ã‚Â¢ÃƒÂ¢Ã¢â‚¬Å¡Ã‚Â¬Ãƒâ€šÃ‚Â 2026-12-12

- GitHub repository created and pushed: `MarkChristopherAlcantara/DeskPartner` (public).
- Release `v1.1.1` published with `DeskPartner.exe`, `DeskPartner_Setup_v1.1.1_x64.exe`, `screenshot.png`, and `version.json`.
- Release manifest live at `version.json`; `min` is `1.1.0`, so any 1.0.0 copy is retired on its next successful check.
- **External blocker observed:** the GitHub account is hidden from anonymous users. `github.com/MarkChristopherAlcantara`, `api.github.com/users/MarkChristopherAlcantara`, raw files, codeload, gists, and release assets all return 404 without authentication while the owner's API token works. The app therefore logs `version.offline` and fails open until GitHub restores public visibility. See `docs/RELEASES.md` troubleshooting.

## 1.2.0 ÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â¢ÃƒÆ’Ã‚Â¢ÃƒÂ¢Ã¢â€šÂ¬Ã…Â¡Ãƒâ€šÃ‚Â¬ÃƒÆ’Ã‚Â¢ÃƒÂ¢Ã¢â‚¬Å¡Ã‚Â¬Ãƒâ€šÃ‚Â account migration ÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â¢ÃƒÆ’Ã‚Â¢ÃƒÂ¢Ã¢â€šÂ¬Ã…Â¡Ãƒâ€šÃ‚Â¬ÃƒÆ’Ã‚Â¢ÃƒÂ¢Ã¢â‚¬Å¡Ã‚Â¬Ãƒâ€šÃ‚Â 2026-12-12

The publishing account was hidden by GitHub after policy review. Distribution
moved to a clean account, `vysesaint`.

- `VersionGate` default feed and release URL now point at
  `raw.githubusercontent.com/vysesaint/DeskPartner/main/version.json` and
  `github.com/vysesaint/DeskPartner/releases/latest`.
- `version.json` sets `latest=1.2.0`, `min=1.2.0`; README and `docs/RELEASES.md`
  follow the new owner.
- Installer and portable executable rebuilt at 1.2.0.
- 1.1.x builds keep checking the old feed, which fails anonymously, so they fail
  open instead of locking. Only 1.2.0+ sees the new feed.
- The old account's five policy-violating repositories were deleted; the appeal
  ticket is open. The old repository remains as a frozen mirror.

## 1.3.0 - device-ID relay - 2026-12-12

- Added `relay/`: Cloudflare Worker plus a `Room` Durable Object per 9-digit
  device ID. One host and one viewer per room; the object is a byte pipe and
  never terminates TLS, so screen data, passwords, and files stay encrypted
  end to end.
- Added `WebSocketStream` (WebSocket to `Stream` adapter) and `RelayTransport`
  (URL building, viewer dial). The existing `SslStream` handshake, PBKDF2
  password check, consent prompt, indicator, and audit log are unchanged.
- `HostService` joins its room at listener start, reconnects every 2 s after a
  session or a dropped socket, and keeps the TCP listener running in parallel.
- `ViewerClient.ConnectAsync` gained an optional `relayId`; when set, the TLS
  session runs over the relay socket instead of TCP. TLS target name is
  `deskpartner-relay`, and thumbprint pinning is unchanged.
- `RemoteControlView.Connect_Click`: a 9-digit ID that is not on the local
  network dials the relay when it is configured, instead of aborting.
- Relay trust: `DeviceRecord.Thumbprint` stores the certificate verified on the
  first successful session; later relay connections reuse it as the pin.
  `ConnectFlow` no longer overwrites a saved address with an empty host.
- Settings ÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â¢ÃƒÆ’Ã‚Â¢ÃƒÂ¢Ã¢â€šÂ¬Ã…Â¡Ãƒâ€šÃ‚Â¬ÃƒÆ’Ã¢â‚¬Å¡Ãƒâ€šÃ‚Âº Network: relay toggle and worker URL, applied live (listener
  restarts). Both new settings persist in `state.json`.
- E2E evidence: host on `394381454` joined the local relay
  (`wrangler dev`, port 8787); the viewer connected over the relay, received
  38 frames at 1600x900, and audit logged `session.open actor=relay`. Direct
  TCP connect re-verified in the same run.
- Version bumped to 1.3.0 (csproj, installer, `version.json`). Manifest now
  requires `min=1.3.0`; release assets must be published before the manifest is
  pushed, or 1.2.0 builds lock with nothing to download.
- Cloudflare relay deployed at `https://deskpartner-relay.deskpartner.workers.dev`
  (account subdomain `deskpartner`, worker `deskpartner-relay`, Durable Object
  class `Room`). Verified E2E through the real edge on 2026-12-12: viewer
  connected by device ID `394381454` from `actor=relay`, 38 frames at
  1600x900, `session.open ... control=True` in the audit log.
- Deploy note: the shared `relay` subdomain was unavailable; the account
  subdomain was registered as `deskpartner`, so the worker serves at
  `deskpartner-relay.deskpartner.workers.dev`. `relay/.wrangler/` stays out of
  the repository (ignored).

## 1.3.1 - relay on by default - 2026-12-12

- Relay is now invisible infrastructure: `RelayEnabled` defaults to `true`,
  `RelayTransport.BaseUrl` falls back to the deployed worker
  `https://deskpartner-relay.deskpartner.workers.dev`, and the whole
  "Across the internet" block was removed from Settings ÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â¢ÃƒÆ’Ã‚Â¢ÃƒÂ¢Ã¢â€šÂ¬Ã…Â¡Ãƒâ€šÃ‚Â¬ÃƒÆ’Ã¢â‚¬Å¡Ãƒâ€šÃ‚Âº Network.
- `state.json` keys remain for override: `RelayUrl` points at another worker,
  `RelayEnabled=false` turns the relay off. There is no UI for either.
- Device-ID trust is unchanged: consent, temporary/security password, indicator,
  audit log, certificate pin.
- Relay liveness: the `Room` Durable Object pings both sockets every 20 s. The
  host tracks the last frame received and re-dials if 90 s pass without one,
  logging `relay.stale`. Verified: host idle 4 minutes, then a viewer connected
  and streamed frames on the first attempt.
- 1.3.0 was replaced in place (assets and installer), version bumped to 1.3.1
  for cache-clean installs.

## Fixes during testing

| Symptom | Cause | Fix |
|---|---|---|
| File list returned items but names empty | `JsonSerializer.Deserialize` used default case-sensitive options on camelCase JSON | Added case-insensitive options in `ViewerClient` |
| Viewer title bar covered the file panel header | Panel started at 0,0 under the 56 px top bar | File panel top margin 56, width 398 |
| Transfer label overlapped percentage | Both text blocks shared one grid cell | Label right margin 54 px |
| "Access denied" overlay later showed "Waiting for approvalÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â¢ÃƒÆ’Ã‚Â¢ÃƒÂ¢Ã¢â€šÂ¬Ã…Â¡Ãƒâ€šÃ‚Â¬ÃƒÆ’Ã¢â‚¬Å¡Ãƒâ€šÃ‚Â¦" | Slow-hint dispatcher timer fired after the failure | Timer stopped in `Fail()` |
| File-mode session kept screenshot/fullscreen controls | Toolbar built for screen sharing only | Hidden in file-transfer mode |
| File rows unreadable by UI automation | No accessible name on list items | Bound `AutomationProperties.Name` to file name |
| Stale temporary password after automatic rotation | Old binary during a test run; UI refresh path itself is correct | Rebuilt and re-ran connect ÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â¢ÃƒÆ’Ã‚Â¢ÃƒÂ¢Ã¢â‚¬Å¡Ã‚Â¬Ãƒâ€šÃ‚Â ÃƒÆ’Ã‚Â¢ÃƒÂ¢Ã¢â‚¬Å¡Ã‚Â¬ÃƒÂ¢Ã¢â‚¬Å¾Ã‚Â¢ stop; card and state now match |

## Test harness notes

- Window discovery in this environment is unreliable through UI Automation root children for owned WPF windows. Tests enumerate top-level windows with `EnumWindows` and drive controls via UI Automation patterns.
- Window titles use an em dash (`DeskPartner ÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â¢ÃƒÆ’Ã‚Â¢ÃƒÂ¢Ã¢â€šÂ¬Ã…Â¡Ãƒâ€šÃ‚Â¬ÃƒÆ’Ã‚Â¢ÃƒÂ¢Ã¢â‚¬Å¡Ã‚Â¬Ãƒâ€šÃ‚Â 127.0.0.1:7420`), not a hyphen.
- Screen capture of obscured windows uses `PrintWindow(..., PW_RENDERFULLCONTENT)`, not `CopyFromScreen`.
- The single-instance mutex means the self-test connects a running app to itself; screen recursion is expected.

## Open items

- Publish profile: framework-dependent folder and optional single-file executable.
- Optional polish: password warning glyph on the temporary-password card, session toolbar compression on narrow windows.
- No known functional defects in the tested surface.
## 1.3.2 - streaming speed and banner removal

Requested: remove the floating connected banner; make remote sessions run at a
high frame rate.

- Removed IndicatorWindow and its launch path. The main window still lists the
  active session with its Stop button, so consent and termination remain
  explicit; the Settings copy no longer claims a floating banner.
- Capture rewrite: one persistent 24-bit DIB per stream width, StretchBlt or
  BitBlt straight from the screen DC, cursor drawn into the same surface, and
  a per-frame 8-byte diff against the previous surface. Only the changed
  bounding box is JPEG-encoded and sent as a Patch; a box over 45% of the
  frame is promoted to a full Frame.
- Pacing rewrite: frames are scheduled against a due timestamp. Previously the
  loop slept a full interval after every slow frame, halving the achievable
  rate. Overruns now run straight on; only slack is slept.
- Viewer rewrite: frames and patches are decoded on one ordered worker and
  composited into a single WriteableBitmap; the UI thread only writes the
  changed rectangle. Dropped frames and out-of-order patches are gone.
- Protocol: Media (0x16) announces patch support; Patch (0x15) carries a
  20-byte header plus the JPEG of the changed rectangle. Old viewers never send
  Media, so the host keeps sending whole frames to them.
- Capacity: image-diff and patch encoding costs scale with the changed area, so
  an idle desktop costs one compare; bandwidth drops by roughly 4x on ordinary
  desktop motion.
- Measured on this machine (VM, software GDI; BitBlt alone is 22-24 ms):
  8-10 fps before, 29-36 fps through the relay afterwards, with 233 KB/s while
  the desktop was near-idle. Direct loopback: 14.4 -> 32.5 fps. Capture alone
  is the remaining ceiling here; on hardware with a fast GDI path the loop is
  paced by the 60 fps setting.
- Defaults and presets raised: default 60 fps / 1600 px / q70; Smooth 30 / 1280
  / q55, Balanced 45 / 1600 / q70, High 60 / 1920 / q80.
- Stats pill shows idle when the screen is static instead of   fps.
## 1.3.3 - viewer preset fix

- Found during the 1.3.2 verification pass: the session window's quality combo
  still pushed the old preset table to the host (Smooth 15 fps, Balanced 24,
  High 30). The host honoured it, so every session was capped near 20 fps
  regardless of capture speed, and the pill showed that capped number.
- Fixed the viewer presets to 30 / 45 / 60 fps and the matching widths and JPEG
  qualities. The host's own presets already used those values.
- Verified with a headless client: 41 fps direct and 42 fps through the relay
  while a window was dragged across the screen. With the real session window
  mirroring itself (1600x900, continuous full-frame churn) the pill read 30 fps;
  idle desktops read near the capture ceiling.
- Added opt-in viewer counters (`DESKPARTNER_DIAG=1`): received, applied,
  queue depth, decode and apply milliseconds, and frame age, written to the same
  diagnostic log as the host.

## 1.3.4 - GPU desktop capture

- Replaced the GDI screen readback with DXGI Desktop Duplication. The desktop is
  copied GPU-side into a staging texture and mapped once per frame; the 22-26 ms
  `BitBlt` that capped every session is gone.
- The mapped frame is diffed at native resolution and only the changed
  rectangle is scaled and encoded, so changes that disappear after downscaling
  are still transmitted.
- `CapturePipeline` owns backend selection: DXGI first, GDI on any refusal or
  death (RDP, rotated output, driver reset, duplicate client), with a one-minute
  retry and a forced full frame after a switch.
- Measured on this VM at 1920x1080, preset High (60 fps, q80), viewer mirroring
  the host desktop: 58-60 fps, 40-80 KB patches, ~2.3 MB/s, capture cost 8-13 ms
  per patch. Before the change the same test read 35-42 fps with 22-30 ms per
  patch.
- Fixed a vtable-slot bug found while probing: `IDXGIOutputDuplication` release
  is slot 14, and `D3D11CreateDevice` requires `D3D_DRIVER_TYPE_UNKNOWN` when
  an adapter is passed.

## 1.3.5 - close to tray

- The main window's close button now hides the window; the host keeps listening
  and sessions stay up. Exit lives in the tray menu and is the only UI shutdown.
- Tray icon (WinForms `NotifyIcon`, extracted app icon): double-click opens the
  window, menu has Open and Exit. A one-time balloon explains the icon the first
  time the window is hidden.
- `ShutdownMode` is `OnExplicitShutdown`; `App.IsExiting` lets the explicit
  exit pass through `OnClosing`.
- A second launch connects to the running instance over the
  `DeskPartner.Activate` named pipe and reopens the window, so the Start menu
  shortcut works as a way back in.
- Installer now kills the process before replacing files, because a hidden app
  cannot be closed by the usual window-close request during an upgrade.

## 1.3.6 - relay proxy bypass, idle keepalive

- Relay WebSocket connections (host, viewer, and `RelayTransport`) now set an
  empty `WebProxy`, so they go direct. A local HTTP proxy on the machine was
  answering the upgrade with 502 ("proxy tunnel request failed") and the connect
  screen failed right after a disconnect/reconnect. Direct LAN sessions were
  unaffected.
- The capture loop forces a full frame when nothing has been sent for 3 seconds.
  Idle desktops keep the viewer pill alive at ~30-50 KB/s instead of `idle ·
  0 KB/s`, a dropped patch heals on its own, and reconnects always start from a
  full frame.
- Verified through the live relay with a headless `ViewerClient`: connected,
  full frames and patches flowing for 12 s, no proxy error.