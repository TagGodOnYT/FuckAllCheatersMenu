# FACM v0.8.21: contextual movement detection

## Verified source mechanics
Studied the decompiled `Industry-Gtag/GTFiles` snapshot at commit
`25717d0401f756f9a8a2beee190b7f01ee29f5b5`, notably
`GorillaTagManager.LocalPlayerSpeed`, `InterpolatedInfectedJumpSpeed`,
and `GTPlayer` jump and moving-surface code.

The familiar **6.5 m/s** value is the default **jump-launch speed cap**
assigned by the game's disconnect reset, not a verified universal maximum
world-space movement velocity. The normal, fast and infected boost settings
are scene-configured and should be read at runtime.

## Detector
- Only the active vanilla `GorillaTagManager` (Tag/Infection) or
  `CasualGameMode` is evaluated. Other, unknown, custom, Hunt,
  Paintbrawl and special movement modes are **not classified**
  by these thresholds.
- Sample remote head position every 0.25s. Measure **horizontal X/Z**
  displacement divided by elapsed time. Do not compare full 3D head distance.
- Discard a sample when downward velocity is at least 2.5 m/s. This avoids
  counting normal falling as a movement anomaly. Skip invalid or stale frames.
- Normal players use the game's `slowJumpLimit` as their launch reference.
- Rock Monkey uses `max(fastJumpLimit, slowJumpLimit * 3)` as a conservative
  launch reference. The 3x is a user-provided safety allowance, **not** a
  verified number from current build.
- Lava Monkey uses the game's infection interpolation:
  `lerp(slowJumpLimit, fastJumpLimit, (participating - infected) / (participating - 1))`
  with edge cases clamped. As infection spreads, the allowance decreases.
- Horizontal detection threshold is `max(20, 2.75 * roleLaunchReference + 4)`
  m/s. Example assuming a normal jump reference of 6.5 m/s:
  normal **21.9 m/s**; Rock (3x launch reference) **57.6 m/s**.
  These are conservative **heuristic flags**, never absolute legal speeds.
- Three consecutive exceeding samples are still required, with a per-user
  60s cooldown. Any falling or slow sample resets the streak. A role change
  resets the streak as well.
- The log names the role, horizontal peak and dynamic threshold, and uses
  incident schema `facm.incident.v2`. Unverified evidence is queued for
  manual review only; no game backend reports are sent.

The detector may miss cheating during falls, intentionally favoring fewer
false accusations. Legitimate moving platforms, zip lines, water currents,
network jitter and teleporting game mechanics can still produce anomalous
horizontal displacements; never equate a client-side flag with cheating.

## Checkpoint
Prior commit: `f69ced4338df5e1ab2ef7702b3848f4c1e36764d`. All this feature's source changes are in one
commit. Compile and test against the actual installed Gorilla Tag managed
assemblies before release.

## v0.8.22 QA adjustment: support vanilla Casual

The first contextual version conservatively skipped all non-Tag manager
types. A source check confirmed `CasualGameMode : GorillaGameManager`
uses the base slow-speed setup, so vanilla Casual is now evaluated
with `slowJumpLimit` and the same horizontal/falling filter.
Unknown/custom/special modes remain out of scope.
Rollback: `de5eefafa1988b7674e3c3baf6476ff8ec1f211f`.
