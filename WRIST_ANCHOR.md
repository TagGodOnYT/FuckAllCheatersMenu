# FACM v0.8.25: anchor the menu bottom to the wrist

The previous position hardcoded the *middle* of a tall menu relative to the
hand. Its bottom edge therefore ended up considerably below/behind the wrist.

This revision places the bottom of the 0.459m-high frame at an explicit
hand-local wrist anchor: 0.026m in toward the wrist surface, 0.045m
toward the forearm, and 0m up/down. The menu center is derived from the
panel's height and the already existing fixed panel rotation:

`centerLocal = wristBottom + (panelRotation * Vector3.up * 0.459f/2)`

No separate editable base-position configuration is reintroduced.
The existing dynamic player-scale compensation applies to both the anchor
and the whole menu. The entire profile side panel moves with the root.

This geometry is still **unverified in headset**. If the wrist transforms
on the current Gorilla Tag build use a different orientation, adjust these
three code constants, not a menu config setting. This feature has no new
polling or runtime allocations.

Rollback: `86148a9fcc27b9b25a06d826b55c9b917318601c`.
