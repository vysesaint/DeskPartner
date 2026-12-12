# DeskPartner

DeskPartner is an independent, clean-room Windows remote-desktop application built in response to the DeskIn desktop client. It reproduces the working model — a stable device ID, a rotating temporary password, explicit on-device consent, an encrypted peer-to-peer session, screen sharing, input control, clipboard sync, and file transfer — without using any DeskIn code, binaries, assets, or cloud services.

The UI follows the general layout of the reference product: a 224 px sidebar, light surfaces, blue accent, device cards, and a Connect panel. Branding, icons, text, and the promo area are original.

## What is inside

| Area | Implementation |
|---|---|
| Runtime | C# / .NET 8, WPF (`net8.0-windows`) |
| Transport | TLS 1.2/1.3 over TCP (`SslStream`), self-signed 2048-bit RSA certificate persisted with DPAPI |
| Identity | 9-digit device ID, 8-character temporary password, optional PBKDF2 security password (SHA-256, 120 000 iterations) |
| Discovery | UDP broadcast on port 7421 with certificate-thumbprint pinning |
| Relay | Optional Cloudflare Worker + Durable Object relays device-ID sessions across NAT; TLS still runs end to end, so the relay sees ciphertext only |
| Sessions | Explicit consent dialog (30 s auto-deny), on-screen session indicator with Stop, audit log of every event |
| Screen | GDI capture of the selected monitor, JPEG frames, cursor composited, up to 60 fps configurable |
| Input | `SendInput` mouse and keyboard forwarding, wheel, full-screen mode |
| Clipboard | Text-only, both directions, toggleable per session |
| Files | Remote browse, download, upload, progress and completion state |
| Security | Temporary password rotates after every session; optional Windows logon verification; encrypted saved passwords (DPAPI) |
| Updates | Release manifest checked at startup and every six hours; update banner; publisher lock retires older builds and stops their listener |
| Installer | Inno Setup per-user install, Start Menu and optional desktop shortcuts, optional sign-in startup, uninstall entry |

## Build

```powershell
$env:PATH = "C:\Users\Administrator\.dotnet;$env:PATH"
cd src\DeskPartner
dotnet build -c Release
```

Output: `src\DeskPartner\bin\Release\net8.0-windows\DeskPartner.exe`

Single-file publish (self-contained, no .NET install needed on the target):

```powershell
dotnet publish -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
  -p:EnableCompressionInSingleFile=true -o ..\..\dist
```

A published binary is included at `dist\DeskPartner.exe` (71.9 MB).

Installer (Inno Setup 6):

```powershell
& "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe" installer\DeskPartner.iss
```

Produces `dist\DeskPartner_Setup_v1.2.0_x64.exe`, a per-user install with
shortcuts, an uninstall entry, and an optional sign-in startup task.

## Run

Run the executable. The device card shows the ID and temporary password. On the controlling side, enter the 9-digit ID for a LAN or relayed device, or `address:port` (for example `127.0.0.1:7420`), type the password, and press Connect. The controlled device shows a consent prompt; Allow starts the session.

The app refuses to run twice (single-instance mutex). State and audit live in `%LOCALAPPDATA%\DeskPartner`.

## Relay

`relay/` contains a Cloudflare Worker with one Durable Object per device ID. It
moves opaque WebSocket frames between two devices; the TLS session still ends
inside each device, so screen data, passwords, and files stay encrypted end to
end.

```powershell
cd relay
npx wrangler login
npx wrangler deploy
```

Paste the printed `https://deskpartner-relay.<subdomain>.workers.dev` into
Settings › Network and tick **Allow connections through the relay** on both
devices. After that a 9-digit ID connects from any network without a port
forward. See `relay/README.md` for details and limits.

## Known limits

- Internet sessions need the relay worker deployed, or a port forward/VPN. There is no account service; the relay maps device IDs to rooms, not identities.
- The first relayed connection is trust-on-first-use: the viewer pins the host certificate after the first successful session. Clear the device record to re-pair if the host reinstalls.
- One active session at a time.
- No mobile or web clients, virtual display driver, virtual audio, camera redirection, or remote wake.
- The DeskPartner AI page is a local diagnostics panel, not a cloud model.
- Clipboard sync is text only.
- Updates are not installed silently. The lock screen and update banner open the GitHub release page; the owner installs the new build.

See `docs/` for the analysis, architecture, feature checklist, release procedure, and development log.

## Release control

`version.json` in the repository root is the publisher manifest. It is fetched at
startup and every six hours, and the last response is enforced offline.

- Raise `min` to a new version to retire every older build.
- Set `"locked": true` with `lockBelow` to stop a range immediately.
- A locked build covers the whole window, stops the inbound listener, and offers
  **Download the latest version** plus **Check again**.

`docs/RELEASES.md` has the exact manifest shapes and the publish procedure.

GitHub: <https://github.com/vysesaint/DeskPartner>
