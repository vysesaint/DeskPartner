# Releasing DeskPartner

The published build has two moving parts beyond the executable:

1. `version.json` at the repository root — the release manifest the app checks.
2. The GitHub release itself — the download page the lock and update banner open.

Both are public. The raw manifest is fetched from:

```
https://raw.githubusercontent.com/MarkChristopherAlcantara/DeskPartner/main/version.json
```

The app checks it a few seconds after launch and every six hours. The last
successful response is cached in `%LOCALAPPDATA%\DeskPartner\version.cache.json`
and is still enforced offline, so a retired build cannot escape the lock by
disconnecting the network.

## Manifest fields

| Field | Meaning |
|---|---|
| `latest` | Newest published version. Shown in the update banner when it is above the running build. |
| `min` | Oldest version allowed to run. Anything below it locks. |
| `locked` | Hard switch. When `true`, every build below `lockBelow` locks, regardless of `min`. |
| `lockBelow` | Version boundary used with `locked`. Empty means `latest`. |
| `url` | Page opened by **Download the latest version**. Defaults to the latest release. |
| `message` | Text shown on the lock screen and in the update banner. |
| `published` | Informational date. |

The lock screen **stops the host listener** as soon as it appears, so an active
remote session ends and new connections are refused. **Check again** re-fetches
the manifest; if the response permits the build, the listener restarts.

## Publish a normal update

1. Bump `<Version>` in `src/DeskPartner/DeskPartner.csproj`.
2. Bump `#define MyAppVersion` in `installer/DeskPartner.iss`.
3. Build and publish:

```powershell
$env:PATH = "C:\Users\Administrator\.dotnet;$env:PATH"
cd "src\DeskPartner"
dotnet publish -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
  -p:EnableCompressionInSingleFile=true -o ..\..\dist
& "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe" ..\..\installer\DeskPartner.iss
```

4. Set `version.json` to the new `latest` and keep `min` at or below it.
5. Commit and push, then publish the release:

```powershell
gh release create v1.2.0 `
  "dist\DeskPartner.exe" `
  "dist\DeskPartner_Setup_v1.2.0_x64.exe" `
  "docs\screenshot.png" `
  --title "DeskPartner 1.2.0" --notes "..."
```

## Retire older builds

Raise `min` to the new version. Every older copy locks on its next check:

```json
{
  "latest": "1.2.0",
  "min": "1.2.0",
  "locked": false,
  "url": "https://github.com/MarkChristopherAlcantara/DeskPartner/releases/latest",
  "message": "DeskPartner 1.2.0 is required. Download it from the release page."
}
```

## Emergency stop

Lock every build below a version, including ones the `min` rule would allow:

```json
{
  "latest": "1.2.0",
  "min": "1.0.0",
  "locked": true,
  "lockBelow": "1.2.0",
  "message": "This build has been suspended by the publisher. Install 1.2.0."
}
```

Set `"locked": false` to release the stop. A lock only clears when the app
successfully fetches a manifest that permits its version; an offline machine
keeps the last policy it saw.

## Troubleshooting

### Feed or release links return 404 in a logged-out browser

Check `https://github.com/<owner>` in a private window. If the profile itself is
404 while the owner can still push, GitHub has hidden or restricted the account;
`raw.githubusercontent.com`, `codeload`, gists, and release assets then all
return 404 to anonymous users. The app treats an unreachable feed as "no new
policy" and keeps running, so existing sessions are not interrupted.

Until the account is restored, a manifest can be served from any HTTPS host by
setting `UpdateFeed` in `%LOCALAPPDATA%\DeskPartner\state.json` while the app is
closed:

```json
"UpdateFeed": "https://example.com/deskpartner/version.json"
```

The app accepts either the camelCase or PascalCase spelling of manifest fields.
Every check is logged to `audit.log` as `version.check` or `version.offline`.

### A retired build stays locked after the manifest was cleared

The last successful manifest is cached and enforced offline. Press **Check
again** on the lock screen while online; a manifest that permits the version
hides the card and restarts the listener.

## Known boundary

There is no silent installer or background self-update. The lock and banner
open the release page; installing is the user's action. That is deliberate:
a remote-desktop product should not replace its own binary without the owner
seeing it happen.
