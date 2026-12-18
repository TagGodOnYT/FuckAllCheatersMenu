# FACM v0.8.24: Player-scale-aware wrist menu

The root menu, its side panels, buttons, button animation, and attached
fingertip marker now stay proportional to the current in-game player scale.
The game supplies `GorillaLocomotion.GTPlayer.Instance.scale`, which includes
both `ScaleMultiplier` and `NativeScale` (for size-changing features).

- Desired menu/world size ratio: `playerScale`.
- Current hand world scale: `abs(wrist.lossyScale.x)`.
- Menu local scale: `playerScale / handWorldScale`.
- Fixed mount offsets are multiplied by the same local ratio to keep world
  clearance proportional to the actual player's body scale.
- Finger tip extension and physical button touch tolerance also multiply
  by the player's scale, keeping the interaction proportional when tiny.
- Invalid scale values are ignored and extreme values are bounded to
  0.02 through 5.0 to prevent broken transforms.
- This is computed only when the wrist menu is open. It has no disk IO,
  reflection scans, new materials or allocations per frame.

The position remains hardcoded in `WristMenu.cs`, with
`MountPosition = (0.125, 0.055, -0.165)`; this update does not restore
any `[WristMount]` config options.

Previous source commit: `12bc06e6ede054e622cfccc911a0803e01ab1165`.

Runtime testing: Check normal size, smallest achievable game size, returning
to normal size, left/right wrist switch and touching the X button. Verify
the fingertip and button geometry remain aligned on Oculus PC.
