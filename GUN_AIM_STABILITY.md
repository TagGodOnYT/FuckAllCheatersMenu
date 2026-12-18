# FACM v0.8.26: stable, lockable local Profile/Report gun

The prior code used `fingerBone3.position - fingerBone2.position` as the
**ray direction**. On Oculus the finger animates/curls when pressing the
trigger. That caused the beam to swing during selection.

The visual beam still starts at the opposite **index fingertip**, but its
direction now comes from the opposite hand's `Transform.forward`, which
does not change merely because the index finger curls. If the fingertip
bone is unavailable, a small forward offset from the hand is used.

A persistent local endpoint orb shows what is under the ray (at 20Hz).
On an explicit trigger-down edge, the code selects a visible remote rig
and locks the visual beam endpoint to that rig's head. The endpoint
follows the selected player, not the animated finger. Releasing the
trigger, turning the tool off, or leaving a room clears the lock.
Target scans still run **only on trigger press**, not every frame.
All beam/orb objects and the shared material are destroyed on unload.

Only local Profile or Report Draft actions are invoked, never tagging,
RPCs or automated Gorilla Tag reports.

Reference patterns reviewed: Sunny Dee's GunLib; iiMenu GunLib; RIFTIX
Menu/GunLib. This is an independently implemented local-selection tool.

Previous source checkpoint: `c19d0ca6c881e9b1c99c0162a046917e133a3e4d`.
