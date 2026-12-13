# DeskPartner ÃƒÂ¢Ã¢â€šÂ¬Ã¢â‚¬Â Feature Checklist

Legend: **Done** = implemented and exercised; **Limited** = implemented with a stated boundary; **Out** = deliberately not built, labelled in the UI.

## Identity and access

| Feature | Status | Evidence / boundary |
|---|---|---|
| 9-digit device ID | Done | Shown on Remote Control card and Device List, copy button |
| 8-character temporary password | Done | Generated at first run, displayed with show/hide, copy and regenerate |
| Password rotation after session | Done | `RotateTempAfterSession`; verified in `state.json` and UI after connect ÃƒÂ¢Ã¢â‚¬Â Ã¢â‚¬â„¢ stop |
| Manual regenerate | Done | Pencil button rotates immediately and refreshes UI |
| Security password (PBKDF2-SHA256, 120k) | Done | Settings ÃƒÂ¢Ã¢â€šÂ¬Ã‚Âº Security ÃƒÂ¢Ã¢â€šÂ¬Ã‚Âº Set password; auth modes temp / security / either |
| Optional Windows account verification | Done | Settings ÃƒÂ¢Ã¢â€šÂ¬Ã‚Âº Security checkbox; `LogonUser` path |
| Saved device passwords | Done | DPAPI-encrypted blob in `state.json`; opt-in per save dialog |
| Single instance | Done | `Local\DeskPartner.SingleInstance` mutex |
| Start with Windows | Done | Per-user `Run` registry key, reflected in Settings |

## Connection

| Feature | Status | Evidence / boundary |
|---|---|---|
| TLS 1.2/1.3, no plaintext | Done | `SslStream`, both ends require TLS |
| Self-signed certificate, DPAPI protected | Done | `identity.pfx`, 10-year validity, thumbprint shown in Network tab |
| Thumbprint pinning | Done | Discovered peers pin the advertised thumbprint; manual connections expose it |
| LAN discovery (UDP 7421) | Done | Peer list on Remote Control, address + port + thumbprint |
| Direct address connect | Done | `host:port` input; 9-digit ID resolves from discovery, saved devices, or the relay |
| Internet sessions | Done | Built-in Cloudflare Worker relay (`relay/`, on by default, no UI): device-ID rooms, TLS end to end. Direct `public-ip:port` still works |
| Relay host loop | Done | Host joins its room at start and reconnects after each session; listener unaffected |
| Relay pairing limits | Done | One host + one viewer per room, 1 MB pre-host buffer, 15 s host-less timeout |
| Relay trust model | Done | TLS thumbprint pinned from the first successful session (`DeviceRecord.Thumbprint`); consent and password still required |
| Relay deployment | Live | `https://deskpartner-relay.deskpartner.workers.dev`; E2E through the Cloudflare edge on 2026-12-12: device ID `394381454`, `session.open actor=relay`, 38 frames at 1600x900 |
| Wrong password handling | Done | Viewer overlay "Access denied", audit `auth.failed` |
| Access disabled handling | Done | Host returns a clear AuthResult, audited `auth.denied` |
| One session at a time | Limited | Later attempts are refused while a session is active |

## Consent and control

| Feature | Status | Evidence / boundary |
|---|---|---|
| Explicit consent dialog | Done | Shows client name, address, mode; Allow / Deny |
| Auto-deny timeout | Done | 30 s without a response denies and audits |
| Deny path | Done | Viewer shows "Access denied", audit `consent.deny` + `auth.rejected` |
| Session notice with Stop | Done | Main window lists the active session with a Stop button; the floating banner was removed in 1.3.2 |
| Stop from viewer | Done | Disconnect button; audit `session.stop`/`session.close` |
| Audit log | Done | JSON lines: app, host, consent, auth, session, password rotation |
| Open audit log from UI | Done | Settings ÃƒÂ¢Ã¢â€šÂ¬Ã‚Âº Security ÃƒÂ¢Ã¢â€šÂ¬Ã‚Âº Open audit log |

## Screen sharing

| Feature | Status | Evidence / boundary |
|---|---|---|
| Live remote screen | Done | JPEG frames over TLS, cursor composited; capture prefers DXGI Desktop Duplication with a GDI fallback |
| Changed-rectangle streaming | Done | 8-byte diff against the previous surface; only the changed box is JPEG-encoded and sent as a `Patch`; 45% threshold promotes to a full frame |
| Monitor selection | Done | Host enumerates monitors; viewer Display menu switches |
| Quality presets | Done | Smooth 1280/15/55, Balanced 1600/24/62, High 1920/30/72 |
| Custom fps / width / JPEG | Done | Settings ÃƒÂ¢Ã¢â€šÂ¬Ã‚Âº Display sliders and combo |
| Full-screen viewer | Done | F11 or title-bar double-click, Esc exits |
| Close to tray | Done | X hides the window and keeps the host running; tray icon opens it; tray Exit stops the app |
| Frame rate / size / bitrate readout | Done | Status bar in session window; shows `idle` when nothing changes |
| Screenshot of remote screen | Done | Toolbar button saves the last frame |
| Protected-content capture | Limited | Duplication masks protected surfaces and GDI cannot capture some of them; stated in Screen Mgt |
| Virtual display extension | Out | Labelled "NOT IN THIS BUILD"; no kernel driver |

## Input and clipboard

| Feature | Status | Evidence / boundary |
|---|---|---|
| Mouse move, buttons, wheel | Done | `SendInput`, normalized coordinates |
| Keyboard forwarding | Done | Virtual-key down/up, release on focus loss |
| Clipboard text sync | Done | Both directions, toggle in session and Settings |
| Clipboard images/files | Out | Text only |
| File transfer | Done | Browse remote drives, download to `Downloads`, upload into current remote folder |
| Transfer progress and completion | Done | Progress bar, percentage, completed/failed notes |
| Drag and drop | Out | Not implemented |

## UI

| Feature | Status | Evidence / boundary |
|---|---|---|
| DeskIn-like shell | Done | 224 px sidebar, light surfaces, blue accent, device cards, promo strip |
| Remote Control page | Done | Device ID, temporary password, verify checkbox, address box, mode radios, Connect |
| Device List | Done | Recent, saved, own device, search, connect actions, 3-device slot label |
| Settings tabs | Done | General, Display, Keyboard & Mouse, Security, Network |
| Screen Mgt | Done | Monitor list, live preview toggle, honest notes about capture limits |
| DeskPartner AI (BETA) | Limited | Local diagnostics and target reachability test; no cloud model |
| About window | Done | Version, build identity, licence note |
| Toasts | Done | Consistent feedback for copy, save, connect errors |

## Updates and distribution

| Feature | Status | Evidence / boundary |
|---|---|---|
| Release manifest check | Done | `version.json` fetched at startup and every 6 h; cached locally |
| Offline policy enforcement | Done | Last manifest is enforced without network; lock survives restart |
| Update banner | Done | Remote Control page shows `latest` + download link when newer |
| Publisher lock | Done | `min`, `locked`, `lockBelow`; lock screen stops the listener |
| Lock screen actions | Done | Download latest, Check again, Quit |
| Manual check | Done | Settings ÃƒÂ¢Ã¢â€šÂ¬Ã‚Âº General ÃƒÂ¢Ã¢â€šÂ¬Ã‚Âº Updates ÃƒÂ¢Ã¢â€šÂ¬Ã‚Âº Check now |
| Automatic check toggle | Done | Settings ÃƒÂ¢Ã¢â€šÂ¬Ã‚Âº General, default on |
| Silent self-update | Out | Deliberately not built; installing stays a user action |
| Installer | Done | Inno Setup per-user install, shortcuts, uninstall entry, optional startup task |
| Sign-in startup task | Done | Installer creates `HKCU\...\Run\DeskPartner`; Settings can toggle it |

## Not included, by design

- Vendor cloud relay and account system.
- Mobile (iOS/Android), web viewer, browser access.
- Virtual display driver, virtual audio device, camera redirection.
- Remote wake, unattended access before login, UAC elevation service.
- Multi-session concurrency.
- Audio streaming, file drag-and-drop, clipboard images.
