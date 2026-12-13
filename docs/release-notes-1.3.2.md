# DeskPartner 1.3.2

Streaming speed and a cleaner host window.

## What changed

- **Faster sessions.** The viewer now receives only the part of the screen that
  changed, as small JPEG patches composited into one bitmap. Encoding and
  bandwidth scale with motion instead of screen size.
- **Frame pacing fixed.** The host previously slept a full frame interval after
  every slow frame, which is why heavy desktops sat near 8-10 fps. Frames are
  now scheduled against a due time: overruns run straight on, only slack is
  slept.
- **Higher defaults.** 60 fps target; presets are Smooth 30 / Balanced 45 /
  High 60. Width and JPEG quality still adapt automatically when the link is
  slow.
- **Floating connected banner removed** on the controlled machine. The main
  window still shows the active session and its Stop button, and every
  connection is still audited.
- **Smoother viewer.** Frames and patches are decoded in order on a background
  worker and applied as pixel writes; the session no longer drops frames while
  the UI is busy.

Measured on the build machine (a VM with a slow software GDI path, ~24 ms just
to copy the screen): 8-10 fps before, 29-38 fps through the relay afterwards.
On hardware with a normal GDI path the capture loop runs to its 60 fps setting.

## Compatibility

- Hosts and viewers exchange a capability message for patches. A 1.3.1 viewer
  connecting to a 1.3.2 host still receives full frames.
- TLS, consent, temporary/security passwords, thumbprint pinning, file transfer,
  clipboard, and the audit log are unchanged.
- Older builds are retired through the release manifest as usual.
