# DeskIn — Analysis Notes

Date: 2026-12-12
Target: DeskIn desktop client installed at `C:\Program Files\DeskIn` (version reported in UI: 3.3.5.4)
Purpose: understand the product before building an independent equivalent. No DeskIn files were modified, copied, or bundled.

## Inventory

| Path | Role |
|---|---|
| `DeskIn.exe` | Flutter desktop shell (Windows runner) |
| `data\app.so` | Flutter/Dart application code |
| `data\flutter_assets\` | UI assets, fonts, icons |
| `zrtc.dll` (~61 MB) | Native real-time transport engine (capture, encode, session) |
| `zagent.exe` | Native helper process (device agent / elevation) |
| `zrtc` / `zterm` components | Native transport and terminal helpers |
| Driver packages | Virtual HID, virtual audio, indirect display (Idd), camera redirection |
| `config.ini` | Local configuration, install id, service ports |

The client mixes a Flutter UI layer with native C++ engines. Screen encoding and transport are native; the UI is Flutter. A companion service and kernel-mode drivers provide virtual input, audio, and display.

## Product behaviour observed

- **Identity.** Every install presents a 9-digit device ID and an 8-character temporary password. The password rotates per session and can be regenerated manually (eye/pencil icons). A "Verify system password when connecting" option exists.
- **Approval.** Every inbound request raises a modal consent dialog on the controlled desktop with Allow / Deny. The controlling side waits on an approval overlay.
- **Session.** Full remote screen with toolbar: display and quality selection, clipboard toggle, file transfer, fullscreen, disconnect. A floating "session active" indicator with a Stop button remains visible on the controlled machine.
- **Transport.** End-to-end encrypted transport through DeskIn's relay infrastructure (`deskin.io`, `console.deskin.io`), authenticated against an account. Session establishment uses the device ID plus password; TLS protects the channel and traffic relays through the vendor cloud when devices are not on the same LAN.
- **Extras.** Device list with recent and saved devices, screen management (multiple monitors), virtual display extension, audio, camera, and an "AI" beta page. Settings cover General, Display, Keyboard & Mouse, Security, and Network.
- **Visual language.** 800×595 default window, light background `#F5F8FE`, 224 px sidebar, white content, blue accent around `#32A2FF`/`#2F8CFF`, rounded cards `#F4F7FB`, gradient primary button, small gray labels, bold section headings.

## Constraints adopted for the clone

1. No DeskIn binaries, strings, icons, or assets are reused. All text and graphics are original.
2. No vendor cloud. Sessions are direct TCP with TLS; discovery is LAN UDP broadcast.
3. The feature surface is limited to what can be implemented honestly and verified locally. Cloud relay, mobile clients, and virtual drivers are labelled as not included.
4. Consent, authentication, encryption, a visible session indicator, and audit logging are mandatory, not optional.

## Resulting design decisions

| DeskIn behaviour | DeskPartner equivalent |
|---|---|
| Vendor relay, account login | Direct TLS connection, `host:port`, optional LAN discovery |
| Device ID + temporary password | Same model; password rotates after each session, PBKDF2-secured security password optional |
| E2E encryption via relay | TLS 1.2/1.3 with self-signed certificate, SHA-1 thumbprint pinning for discovered peers |
| Flutter + native capture | WPF UI, GDI capture, JPEG frames, `SendInput` injection |
| Multiple monitors, session toolbar | Monitor picker, quality presets, clipboard, files, fullscreen |
| Kernel virtual display / audio / camera | Explicitly excluded and shown as not in this build |
| Vendor AI page | Local connection diagnostics |

## Reference screenshots

Captured during analysis and kept outside the repository at `%TEMP%\opencode\deskin_*.png`. They were used only as visual reference; no pixels are shipped.
