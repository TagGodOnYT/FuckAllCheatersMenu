# FACM v0.8.27 lock visual smoothness

Once a Profile/Report Gun selects a player, the local beam endpoint reads
that rig's head position every render frame while the trigger is held.
This preserves a smooth visible lock when either player moves.

Without a lock, the aiming ray and orb still update at 20 Hz to limit
raycast work. No additional player scans, network RPCs or game reports
are introduced.

Rollback: `d23c6ae5dc8c91fb030c4ec4b72d9cc8a9d2d4e0`.
