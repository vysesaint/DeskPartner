# DeskPartner 1.3.5

Closing the window no longer quits the app. DeskPartner keeps listening in the
notification area, and the tray icon is the way back in.

## What changed

- **X hides instead of exiting.** The host keeps running, sessions stay up, the
  tray icon stays visible. The window leaves the taskbar while hidden so it does
  not clutter it.
- **Tray icon.** Double-click it to open the window, or right-click for **Open
  DeskPartner** and **Exit DeskPartner**. Exit is now the only way to stop the
  app from the UI; Task Manager is no longer needed.
- **Second launch reopens the window.** Starting DeskPartner again from the
  Start menu, desktop shortcut, or pinned taskbar entry brings the hidden window
  back instead of showing "already running" and quitting.
- **First hide shows a tray balloon** so the icon is easy to find; Windows 11 may
  keep it in the overflow menu until it is dragged onto the taskbar.
- **Hidden means hidden.** While the window is closed the app no longer appears
  under **Apps** in Task Manager, only as a background process; the tray icon is
  the way back. That is expected, not a crash.
- **Installer stops the running app** before replacing the exe, since the window
  no longer closes on request. Upgrades no longer need a manual exit first.

## Unchanged

- Streaming, protocol, TLS, consent, passwords, thumbprint pinning, file
  transfer, clipboard, audit log, and the version manifest.
- The host still shows an active session and its Stop control in the main window
  whenever the window is open; every connection is still audited.

## Notes

- If the app is hidden and a remote session connects, the window stays hidden.
  Open it from the tray when you want to watch or stop the session.
- The balloon only appears once per run.
