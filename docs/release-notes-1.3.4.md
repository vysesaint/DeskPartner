# DeskPartner 1.3.4

GPU desktop capture. The host no longer copies the screen through GDI on every
frame, so sessions reach the frame-rate setting instead of the capture wall.

## What changed

- **DXGI Desktop Duplication.** The host duplicates the monitor output, copies
  each frame GPU-side into a staging texture, and maps it once. On the build
  machine this replaced a 22-26 ms `BitBlt` with a 3 ms map, which was the entire
  reason the session pill sat near 20 fps.
- **Native-resolution diffing.** The frame is compared at the monitor's real
  size, then only the changed rectangle is scaled to the session width and
  JPEG-encoded. Motion that is invisible after scaling still counts as a change.
- **GDI fallback.** If duplication is unavailable - RDP sessions, rotated
  outputs, driver refusals, another duplicator already attached - the session
  falls back to the previous capture path automatically. A failed open is
  retried every minute, so a driver recovery is picked up without a reconnect.
  A backend switch forces a full frame; the two paths keep separate baselines.
- **Cursor and patches unchanged.** Cursor movement still produces a cursor-sized
  patch, idle desktops still send nothing.

## Measured

Build machine, 1920x1080 display, session preset High (1920 px, 60 fps, q80),
viewer mirroring the host desktop:

- Before (GDI): 8-10 fps, then 35-42 fps after the 1.3.2/1.3.3 pacing and preset
  fixes, limited by the screen readback.
- After (DXGI): **58-60 fps**, patches of 40-80 KB, about 2.3 MB/s while a window
  is being dragged.
- Capture cost per patch dropped from 22-30 ms to **8-13 ms**, most of which is
  JPEG encode and the map.

## Compatibility

- Protocol, TLS, consent, passwords, thumbprint pinning, file transfer,
  clipboard, and the audit log are unchanged.
- DXGI is a host-side capture change only; viewers do not need to know which
  path produced the frame.
- Older builds are retired through the release manifest as usual.
