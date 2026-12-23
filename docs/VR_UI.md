## Physical button input cooldown (December 23 source update)

All ordinary wrist menu buttons now share a **0.65-second activation
cooldown**. The QWERTY note keyboard uses a separate **0.20-second
cooldown**, so typing remains practical. Pressing a button disarms input
until the pointer has been completely clear of all buttons for 0.10
seconds (0.04 seconds for the keyboard). A tracking-loss frame does not
count as a release. Opening and navigating pages now sets a **hard page-transition
input lock**. The lock stays active regardless of the normal cooldown
until the fingertip leaves *every* physical button hitbox, including
currently unbound keys, continuously for **150ms**. A missing tracking
sample cannot unlock the page. The first frame that unlocks also does
not activate anything, so holding a finger on a button while its action
changes cannot trigger the new page.

The one-second **DEL / HOLD** long-press erase still works independently,
with a separate haptic pulse. The cooldown and input debounce are
implemented in source, but need validation in VR.

## Safety menu organization (December 23 source update)

Safety contains **VR Safety Alerts**, **Movement Evidence**, **Save Local
Evidence**, **Mass Tag Evidence**, and **Disconnect Evidence**. Two
read-only status actions, **Report File Status** and **Departure
Coverage**, now live under **Diagnostics** alongside Show FPS.
Anti-crash protection stays always enabled and is not user-toggleable.

# VR menu, player selection, and input

> A consolidated guide for FACM's wrist menu, local Profile/Report Guns, notifications, and note entry. **Later checkpoints take precedence over older aiming and mounting designs.** This documentation is based on repository source and needs verification in headset.

[Documentation index](INDEX.md) · [Full roadmap / exact rollback commits](ROADMAP.md) · [Reporting and case workflow](REPORTING.md)

## Implementation map

| Feature | C# source |
| --- | --- |
| Wrist menu, cases, keyboard, side panel and physical controls | [`WristMenu.cs`](../WristMenu.cs) |
| Physical button interaction | [`Menu/PhysicalButton.cs`](../Menu/PhysicalButton.cs), [`Menu/MenuEntry.cs`](../Menu/MenuEntry.cs) |
| Profile/Report Gun ray, target lock and beam | [`Core/PlayerTargeting.cs`](../Core/PlayerTargeting.cs) |
| Nameplates, outlines and local notification UI | [`Menu/PlayerNameplate.cs`](../Menu/PlayerNameplate.cs), [`Menu/FlaggedPlayerOutline.cs`](../Menu/FlaggedPlayerOutline.cs), [`Menu/VrSafetyNotifications.cs`](../Menu/VrSafetyNotifications.cs) |
| Controller/menu opening and settings | [`Core/MenuOpenInput.cs`](../Core/MenuOpenInput.cs), [`Modules/LocalMenuSettings.cs`](../Modules/LocalMenuSettings.cs) |

## Current wrist anchoring (v0.8.23–v0.8.25)

The old configurable `[WristMount]` position fields are ignored. v0.8.23 initially hardcoded a local mount of `(0.125, 0.055, -0.165)` with no additional rotation relative to the existing menu alignment. **That was then superseded by v0.8.25's bottom-edge wrist anchoring.**

The latest documented design places the **bottom** of the 0.459 m tall frame at a hand-local anchor approximately **0.026 m toward the wrist surface, 0.045 m toward the forearm, and 0 vertically**. The menu center derives from the bottom anchor and its current panel rotation:

```text
centerLocal = wristBottom + (panelRotation * Vector3.up * (0.459f / 2f))
```

The same root holds the side panels and button geometry. Test the actual current wrist Transform orientation on Oculus and SteamVR before calling this reliable; these are source-level checkpoints.

- Initial hardcoded-mount rollback: `3998b1cca7d824eddde813135af07dcff4b23755`.
- Bottom-edge anchor rollback: `86148a9fcc27b9b25a06d826b55c9b917318601c`.

## Scale-aware menu geometry (v0.8.24)

The current game-reported player scale is read from `GorillaLocomotion.GTPlayer.Instance.scale` (affected by native scale and scale multipliers). Menu/world size, anchor offset, fingertip extension and touch tolerance remain proportional to that scale.

- Wrist world scale estimate: `abs(wrist.lossyScale.x)`.
- Menu local scale proportional to `playerScale / handWorldScale`.
- Ignore invalid scale values and clamp to safe bounds around **0.02–5.0**.
- Compute this when the wrist menu is open; no new disk IO or reflection scanning each frame.
- Source state before player-scale update: `12bc06e6ede054e622cfccc911a0803e01ab1165`.

Test smallest/normal/restored scale, wrist switch, side-panel X, and fingertip touch offsets.

## Local Profile Gun and Report Gun

Both use the **hand opposite the wrist menu**, an explicit trigger action and a visible remote player target. Profile Gun opens a compact **live Player Inspector** panel that refreshes about every 0.2 s while open. Its font is slightly smaller (12pt versus the standard 14pt side page), with grouped Identity / Live Metrics / AC Observations sections, concise total counts and an abbreviated latest reason. Other side pages retain their normal font size. It displays current nickname, user ID, actor, room/player count, distance, ping, FPS, the current total of tracked local anti-cheat SendReport observations, the QuestScore-specific subset, latest reason, and local report marker. When the player disconnects from the Photon room, the inspector freezes its last live snapshot (including AC totals) and shows a separate **red PLAYER LEFT** status in the unused side-panel space, with a LAST SEEN heading. A room change is labeled ROOM LEFT; a temporarily missing rig alone is not treated as a disconnect. The AC nameplate display refreshes every 0.25 s and includes both total tracked and QuestScore counts. **These are observed SendReport counts, not underlying RPC counts or proof of cheating.** Report Gun creates a prefilled local `MANUAL_SELECTION` incident draft, **not a Gorilla Tag backend report**.

An explicit trigger press performs the bounded rig target scan, using head alignment, approximate **45 m** maximum range and static-scene occlusion testing. No remote network calls are required. Only one selection tool is active at once.

The side panel can be closed with a small physical **X**, which uses the existing fingertip touch and cooldown logic. It closes only the panel, not the wrist menu (v0.8.20). Rollback: `dd8bb5bdf634b6033dd93517a27afa9dcca439c5`.

## Beam evolution: historical vs current behavior

**Do not use old versions as the current aiming specification:**

| Checkpoint | Behavior at that checkpoint | Current status |
| --- | --- | --- |
| v0.8.15 Targeting Beam | A local blue/cyan Profile or yellow Report beam used controller forward, updating around 20 Hz. | Historical origin/direction description; colors, local-only design and bounded updates remain relevant. |
| v0.8.17 Finger Gun | Both origin and direction used index finger bones; visual aim and selection shared a finger ray. | **Superseded**: squeezing the trigger curls the finger and could swing the ray. |
| v0.8.26 Aim Stability | Beam origin stays at the opposite hand's distal fingertip, with a small forward fallback if the bone is absent; **direction uses stable `hand.forward`** instead of animated finger bones. Pressing trigger locks the beam to selected remote rig's head until release/disable/leave. | Current documented aiming behavior. |
| v0.8.27 Gun Lock Smoothing | Once locked, beam endpoint follows the target **each render frame**. Without a lock, ray/orb still update at ~20 Hz. | Current documented smoothing behavior. |

The endpoint orb marks aim while idle; selected-player target lock is local and does not modify another player's state, tag them, call game RPCs or send reports. Materials/beam/orb are cleaned up on unload. Reference patterns studied include Sunny Dee's GunLib, ii's Stupid Template, and RIFTIX; FACM's local tool is independently implemented.

Checkpoints: v0.8.17 prior `d449413547388184b6d279395a9045eba32f7ef5`; v0.8.26 prior `c19d0ca6c881e9b1c99c0162a046917e133a3e4d`; v0.8.27 prior `d23c6ae5dc8c91fb030c4ec4b72d9cc8a9d2d4e0`.

## Case review panel (December 23 source update)

Report Gun and incident review cases use the Player Inspector's compact
12pt grouping and 0.2-second live refresh. They show identity, live rig
metrics, AC totals, QuestScore, case reason and draft note. If the player
leaves, the last complete snapshot is frozen and the **PLAYER LEFT**
indicator is red. Last readings persist across opening/closing the
note editor. Redundant Confirm (manual), View ID/Room/Details, and Home's
Hide Side Panel actions were removed. Report Locally and Dismiss still
require confirmation.

## Review note keyboard (v0.8.28 source implementation)

The old paginated A-Z note entry is replaced by a physical **QWERTY keyboard**
in a dedicated panel adjacent to the wrist. While typing it temporarily
replaces the review-detail side page, instead of extending the UI across
three panels. It shows a live multiline preview and a `0 / 140` counter.
Input reuses opposite-hand fingertip touches, menu debouncing, haptic taps,
and scale-aware wrist geometry.

- QWERTY letter rows, **Shift**, **123 / ABC**, Space, period, Done and Cancel.
  Tap **DEL / HOLD** to backspace one character, or hold for one second to
  erase the entire note with a distinct haptic pulse.
- Preset tabs: **Mod Menu** (Tag Gun, Speed Boost, Platforms, Tag All, Crasher,
  general Mod Menu) and **Racism** (Slurs, Hate Speech). Presets **append**
  categorized notes separated by semicolons. They do not overwrite text.
- Done and Cancel both return to review details without erasing the draft.
  Reopening the keyboard on the same case keeps the note; selecting a
  different case starts a separate note.
- Desktop typing continues while the note editor is open. The 140-character
  limit and manual review/report behavior remain unchanged.
- Keyboard meshes, canvases, and physical keys are allocated once per menu.

**Source-only checkpoint:** Not yet built against live game assemblies or
validated in-headset. Check hand reach, touch accuracy, player scale,
key labels, Shift/123 mode, review navigation, and note persistence.

## Input performance / SteamVR investigation (v0.8.5)

An optional native SteamVR joystick-click fallback previously performed an expensive reflection scan roughly every two seconds. This correlated with a two-second VR hitch. Native SteamVR input was then defaulted **off**, enabled by `Settings > Native SteamVR Input` or `[Input] EnableNativeSteamVRInput = true`. When enabled, the code attempts explicit type resolution and limits missing-action retries (at most two, separated by 30 s), rather than unbounded assembly enumeration. Unity XR, Gorilla Tag poller, grip+trigger, hold Y/B and F8 remain available.

**Caveat:** This was a source-level performance hypothesis until the actual build was profiled in VR. It does not establish that the symptom's cause was confirmed.

## Runtime verification

Test Oculus PC/Air Link and SteamVR input where possible, left/right wrist mounting, scale transitions, physical button targeting, fingertip visual origin, stable hand.forward on trigger press, lock to moving rigs, release/unload cleanup, side-panel X reachability, notifications, note keyboard focus and existing BepInEx logs. Do not claim current-build compatibility from code inspection alone.

## December 23: VR notification placement and legibility (source only)

- Move the camera-anchored notification root from `(-0.38, -0.23, 1.35)` meters to `(-0.25, +0.015, 1.20)` meters in camera-local coordinates. This shifts alerts **right and up**, slightly closer, out of the bottom-left peripheral region.
- Slightly reduce UI world scale from `0.0016625` to `0.00155` to limit center-view intrusion at the shorter distance. This keeps the alert stack to the center-left instead of covering the center crosshair.
- Title text 23 -> 25, description 15 -> 18, minimum best-fit 12 -> 14. Make description text brighter for contrast and increase its height from 31 to 38 UI units.
- Camera parenting, 3-card queue, fade animation, timeout and local-only alerts are unchanged. Still requires an in-headset readability and overlap check.
