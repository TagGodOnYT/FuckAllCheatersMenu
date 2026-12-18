# FACM v0.8.23: Hardcoded wrist mount

The menu base position and rotation are no longer read from BepInEx configuration.
The previous `[WristMount]` keys can remain in old config files, but are
**ignored** by the plugin.

Fixed local mount position (meters):
- X = 0.125, unchanged; mirrored when placed on the right hand.
- Y = 0.055, **3 cm higher** than the old default 0.025.
- Z = -0.165, **4 cm farther back** toward the forearm than -0.125.
- Rotation = (0, 0, 0) degrees relative to the menu's existing LookRotation.
All side panels and physical buttons remain children of the same root.

No per-frame configuration reads or new allocations. Position is defined
directly in `WristMenu.cs`.

Rollback source state: `3998b1cca7d824eddde813135af07dcff4b23755`.
