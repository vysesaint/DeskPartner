# DeskPartner 1.3.3

Streaming speed fix and cleaner host window.

## What changed

- **Viewer presets fixed.** The session window's quality picker still sent the
  pre-1.3.2 preset table to the host: Balanced asked for 24 fps at 1600 px,
  Smooth for 15, High for 30. That single message capped every session no
  matter how fast capture was. Presets now match the host: Smooth 30 / Balanced
  45 / High 60.
- **Changed-rectangle streaming.** The viewer receives only the part of the
  screen that changed, as small JPEG patches composited into one bitmap.
  Encoding and bandwidth scale with motion, not screen size.
- **Frame pacing fixed.** The host previously slept a whole frame interval after
  every slow frame. Frames are now scheduled against a due time: overruns run
  straight on, only slack is slept.
- **Floating connected banner removed** on the controlled machine. The main
  window still shows the active session and its Stop button, and every
  connection is still audited.
- **Smoother viewer.** Frames and patches are decoded in order on a background
  worker and applied as pixel writes; the status pill now refreshes once a
  second instead of on every frame.

## Measured

On the build machine (VM, software GDI; copying the screen alone costs 22-26 ms):

- Before: 8-10 fps in the session pill.
- After, direct loopback: 41 fps while a window is dragged across the screen.
- After, Cloudflare relay: 42 fps, about 1.0 MB/s.
- After, worst case (viewer mirroring itself, 1600x900, constant full-frame
  churn): 30 fps at about 2 MB/s, reported by the viewer pill.

Normal desktop motion produces small patches, so real sessions sit near the
capture ceiling of the machine. Hardware with a normal GDI path runs to the
60 fps setting.

## Compatibility

- Hosts and viewers exchange a capability message for patches. A 1.3.1 viewer
  connecting to a 1.3.3 host still receives full frames.
- TLS, consent, temporary/security passwords, thumbprint pinning, file transfer,
  clipboard, and the audit log are unchanged.
- Older builds are retired through the release manifest as usual.
