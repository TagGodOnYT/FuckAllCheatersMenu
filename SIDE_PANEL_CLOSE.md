# FACM v0.8.20: close X on the profile side panel

A small **X** is now drawn at the upper-right corner of the wrist-adjacent profile/detail panel. Touching it with the usual opposite-hand index fingertip closes only the side panel, not the entire main wrist menu. It appears whenever the side panel is shown, including player profile, review detail, and recent-room detail, and disappears when the panel is hidden.

The X is integrated into the existing physical-button touch, haptic and cooldown handling; it does not add another per-frame polling loop or collider. The side-panel background also receives its material in the initial menu paint pass.

Rollback point: `dd8bb5bdf634b6033dd93517a27afa9dcca439c5`.
