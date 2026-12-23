<!-- Canonical detailed roadmap. See ../README.md for quick navigation. Historical checkpoints describe earlier versions; later entries take precedence. -->

# FACM feature goals, status and exact rollback checkpoints

Source branch: `master`. **Current build v0.8.27 has not been compiled
against the installed Gorilla Tag assemblies or tested inside VR.** Every
commit below is a source-control checkpoint, not a claim of runtime success.

## Feature-by-feature checkpoints

| Checkpoint | Feature | Commit | Revert to immediately before |
|---|---|---|---|
| Baseline | v0.8.5 Oculus SteamVR-stutter fix | `4c19ce4636966e75d1c0cb29880b44b6c8c0072b` | prior v0.8.4 |
| 1 | v0.8.6 evidence room-code field, pending-review foundation | `9e64b91eae323c26729e179b4996c5b9cce0c07e` | `4c19ce4636966e75d1c0cb29880b44b6c8c0072b` |
| Roadmap | Goals and rollback instructions | `dbb2035c75b951b9217d61a21b033b587c9a6cc4` | `9e64b91eae323c26729e179b4996c5b9cce0c07e` |
| 2 | v0.8.7 incident-review subpage, VR note entry, confirm/dismiss | `8bc49ec50dcb2a499fc146d212cb0b33a987e14b` | `dbb2035c75b951b9217d61a21b033b587c9a6cc4` |
| 3 | v0.8.8 Profile Gun and wrist-side information panel | `a95215ce33739f0c2e939fb9d45de6ef2e271bb6` | `8bc49ec50dcb2a499fc146d212cb0b33a987e14b` |
| 4 | v0.8.9 Report Gun with prefilled local draft, confirmation required | `2b9e08fa61c85d3bcf28b5631a43dad8dbac954e` | `a95215ce33739f0c2e939fb9d45de6ef2e271bb6` |
| 5 | v0.8.10 persistent manual local reports, yellow ESP and nameplate tag | `b4e45e54bcf6a43b0da2385c642d2ab966edab3f` | `2b9e08fa61c85d3bcf28b5631a43dad8dbac954e` |
| 6 | v0.8.11 recent-rooms history and last-known counts | `e661db9a881a99107a640045d1d05dceb7a4aa70` | `b4e45e54bcf6a43b0da2385c642d2ab966edab3f` |
| 7 | v0.8.12 quick-join with creation fallback suppressed; careful not-found pruning | `07f7c286695be24e97dccbb12818a0864a0a1812` | `e661db9a881a99107a640045d1d05dceb7a4aa70` |
| QA | v0.8.13 capture event's room, migrate old TSV header, save room counts | `3761b4db34ffb074484b2a5e4221a6f2c2701d31` | `07f7c286695be24e97dccbb12818a0864a0a1812` |
| QA | v0.8.14 run TSV migration only once | `3722c8ca5ceb6397f40d780575b895b6f2477e2c` | `3761b4db34ffb074484b2a5e4221a6f2c2701d31` |
| Polish | v0.8.15 explicit gun aiming beams, bounded 20 Hz updates | `27936aa2c50842ef80e889c9834ffcc24485f715` | `3722c8ca5ceb6397f40d780575b895b6f2477e2c` |
| QA | v0.8.16 separate review notes by player and add desktop typing | `c24322580ffbe07424b776d1954a5d179a212cab` | `27936aa2c50842ef80e889c9834ffcc24485f715` |

## Operating behavior

- A movement anomaly or observed game anti-cheat call creates a **review candidate**, not a confirmed cheating verdict. Opening the wrist menu after a new candidate takes you to its detail subpage. Notes can be entered with VR controls or (when available) a PC keyboard.
- Confirm and Dismiss produce manual assessments. **Report Locally** is a separate, explicitly confirmed action: it persists the user ID, paints a yellow local ESP outline, and places **YOU REPORTED THIS USER** on that person's nameplate.
- The Profile Gun displays locally known details (nickname, user ID, actor, room, population and observed stats) on a wrist-side panel. The Report Gun starts a local draft. Neither tool sends an official game report. The beam is local only.
- A recent room is saved **only if you actually joined it**. Historical counts say *last observed*, not live. A live player count is shown only when you are actually in that room.
- Quick Join uses the game's normal connection flow but prevents its room-creation fallback during the explicit quick-join action. It prunes an entry only if every configured region explicitly responded not-found (Photon 32758). Failed/unknown/full/private/unlisted does not imply nonexistent.
- Evidence TSV and JSONL include the cached room code associated with the observation. The observed room is captured when the event enters the queue, not when a later frame writes it. Old TSV files are migrated once on the background writer.
- No automatically submitted game reports, no room-code enumeration, no external player lookup, no remotely visible markings.

## Reverting safely

From a clean working tree, to undo one **independent** feature commit:

```powershell
git revert <feature-commit-sha>
```

To go back to the exact source state before a feature, check out its **pre-feature**
commit in a new branch rather than resetting shared history:

```powershell
git switch -c test-before-feature <pre-feature-sha>
```

If later feature commits use types added by an earlier one, reverting the earlier
commit alone will break the build; revert dependent commits in reverse order
or use a branch at the pre-feature checkpoint.

## Runtime verification still required

1. Build on the player's Windows machine with the **actual** Gorilla Tag
   `Assembly-CSharp.dll` and BepInEx dependencies: `dotnet build -c Release`.
2. Verify both Oculus PC and (if possible) the friend's SteamVR route.
3. Verify menu pagination, note keyboard, case review persistence, profile/target
   ray direction, yellow vs red overlays, local tags and unload cleanup.
4. Verify recent-room join behavior on existing/full/missing/connection-failed rooms,
   across regions. Never test arbitrary strangers' rooms without permission.
5. Check profiler frame timing and BepInEx log for errors. A static review is
   **not** a substitute for an actual game test.

## v0.8.17 through v0.8.20: UX and report-quality checkpoints

| Feature | Commit | Pre-feature rollback point |
|---|---|---|
| Index-finger gun aiming for both Profile and Report (v0.8.17) | `72f344eb7b486903d972ca2f43b4f9960d728d91` | `d449413547388184b6d279395a9045eba32f7ef5` |
| Anti-cheat review only after local observed-report count rises above first baseline (v0.8.18) | `fa202228e06a618cf7039ed5524b2a08103a3457` | `72f344eb7b486903d972ca2f43b4f9960d728d91` |
| Human-readable `FACM-Reports.txt` alongside JSONL and TSV (v0.8.19) | `dd8bb5bdf634b6033dd93517a27afa9dcca439c5` | `fa202228e06a618cf7039ed5524b2a08103a3457` |
| Touchable close **X** on wrist side panel (v0.8.20) | `84552a3a5f578af9c0bc50bf2dbba57ba0fee0e7` | `dd8bb5bdf634b6033dd93517a27afa9dcca439c5` |

All checkpoints above are **source commits**, not runtime-tested releases. They should be compiled against the actual installed Gorilla Tag assemblies and verified in VR before claiming compatibility. The input gun points from finger bones and does **not** use controller-forward angles anymore; finger tracking availability should be checked for both Oculus and SteamVR. The observed AC count refers to local `MonkeAgent.SendReport` calls, not a server-exposed anti-cheat score.

## v0.8.21 checkpoint: context-aware horizontal movement evidence

Replaces the blanket 45 m/s **3D head displacement** rule with a conservative
contextual horizontal-only threshold. Rock has a 3x base allowance, Lava
follows infection interpolation, and downward falling samples are ignored.
Unrecognized game modes are skipped, and every finding remains unverified.
Prior rollback commit: `f69ced4338df5e1ab2ef7702b3848f4c1e36764d`.

## New menu checkpoints: v0.8.23 and v0.8.24

| Feature | Commit | Source state before feature |
|---|---|---|
| Hardcoded menu mount 3 cm up / 4 cm back; removes config mount values | `12bc06e6ede054e622cfccc911a0803e01ab1165` | `3998b1cca7d824eddde813135af07dcff4b23755` |
| Dynamic wrist menu size, offset, fingertip marker and touch tolerance using GTPlayer.scale | `f3e58654499737c9ab562464f418b883a62e6eb0` | `12bc06e6ede054e622cfccc911a0803e01ab1165` |

## Deferred goal: flight / platforms review candidate

**Not implemented.** Proposed heuristic: a player appears airborne for
more than one second without descending. This is **not** sufficient proof of
flight or platforms. A remote head position is not a reliable ground-contact
sensor. Legitimate gliding, ziplines, handholds, physics platforms, prolonged
jumps, climbing, water, changes of scale, and network interpolation can all
produce the same observation. A future design should:
- Establish an authoritative or reliable remote ground/contact observation,
  not infer ground state purely from head height.
- Distinguish actual horizontal displacement, vertical motion and moving
  surfaces. Exclude valid transport and environmental mechanics.
- Track a duration and consecutive samples with tolerance for packet jitter,
  deserialization corrections and teleport transitions.
- Only create an *unverified* local review candidate after sustained,
  corroborated evidence. Never mark a player or submit a game report on this
  heuristic alone.
- Remain disabled until we can validate both legitimate platform and flight
  behavior in controlled test rooms.

This goal is recorded only; no code was enabled or thresholds changed.

## v0.8.25-0.8.27: wrist anchoring and stable local gun aiming

| Feature | Commit | Source state before |
|---|---|---|
| Attach bottom frame edge to wrist, using frame half-height instead of a drifting center offset | `c19d0ca6c881e9b1c99c0162a046917e133a3e4d` | `86148a9fcc27b9b25a06d826b55c9b917318601c` |
| Fix trigger-curled finger rotation affecting gun aim; stable hand.forward ray; local endpoint orb and selected-player lock until release | `d23c6ae5dc8c91fb030c4ec4b72d9cc8a9d2d4e0` | `c19d0ca6c881e9b1c99c0162a046917e133a3e4d` |
| Refresh locked target's beam at display framerate; keep idle raycasts 20 Hz | `54b5347221afd2813a32b16e5b6b77fa088a3374` | `d23c6ae5dc8c91fb030c4ec4b72d9cc8a9d2d4e0` |

**In-game verification still required:** Oculus left and right hand mounts,
scaled wrist avatar, bottom-frame touch alignment, controller pointing axis,
index-finger beam origin, selecting a moving player, and trigger-release lock
cleanup. Only client-local Profile and Report Draft actions are supported;
no gameplay tag attacks or automatic game reports are implemented.

The implementation uses ideas from publicly available Gorilla Tag menu
gun libraries for local pointer stability and target locking:
`sunny-dee-71/Sunny_Dee-s-Gtag-GunLib`,
`AltAchiever1/II-s-Stupid-Template`, and
`OMalley1112/RIFTIX-Menu`.

## Planned (not implemented): staff-arrival / rapid-departure correlation

Research whether a player disappears from the Photon room shortly after a
**positively identified** moderator joins, while the departing player was last
observed away from normal room-exit controls or map transition zones.

- Observe Photon room joins and leaves, and cache actor/user mapping, recent
  rig positions, position timestamps, room/game mode, and the join/leave times.
  A departing rig may already be destroyed when the departure callback fires.
- Verify moderator identification independently. Cosmetic IDs alone are not
  authenticated staff identity, and a rig/cosmetic may load after the join event.
- Establish the actual legal exit mechanisms per map/build first. Players can
  leave away from GorillaComputer (map transitions, exiting the application,
  connection loss, game or headset interruption, custom-map watch exits).
  "Not near the computer" is **not** proof of anti-moderator behavior.
- Initially log only short-window coincidence as an **unverified observation**.
  Consider a local review candidate only with repeated, corroborated patterns;
  never automatically report, label someone a cheater, or punish a player.
- Test with controlled legitimate departures, staff arrivals, network lag,
  map changes, private/public rooms, and disappearing/missing VRRigs.
- Do not ship a proximity-based flag until false-positive behavior is measured.

## Planned (not implemented): simplify case review decisions

- Remove the redundant top-level **"Confirm (manual)"** button from the
  case detail menu. This is a distinct choice, not the existing confirmation
  prompts.
- Keep **"Report Locally"** and **"Dismiss"**, each with its own existing
  **Yes / No (Return)** confirmation or cancellation step.
- Preserve review notes, details, list refresh, local report bookkeeping,
  and the distinction between manual decisions and actual game reports.
- No automatic game report or change to evidence classification.

## Planned (not implemented): recover previously confirmed local cases

**Problem:** the redundant "Confirm (manual)" case action looked to the user
like the way to report locally. They entered detailed notes but selected that
action instead, which closed cases as `confirmed_by_user` without applying
the local report marking.

- Add a **Review History / Recover Confirmed** view for past manually
  confirmed cases, including existing player details, room, timestamps,
  evidence type and **saved notes**.
- Read existing `facm.manualReview.v1` events from `FACM-Reports.jsonl`
  (and its rotated `.previous` file when present). Use a bounded,
  background-safe load that cannot stall the VR frame. Do not assume files
  beyond the retained history exist.
- Permit an explicit **Mark Reported Locally** decision with its own Yes /
  Cancel prompt; reuse the existing local report callback/marking semantics.
- Append an amendment/reclassification event referencing the original review
  ID and preserving the original event and notes. Do **not** silently rewrite
  or delete evidence or duplicate the case, and avoid reapplying an amendment.
- Cases already `reported_locally` or dismissed are not silently promoted.
  The local report marker remains a client-local user decision; do not claim
  that a Gorilla Tag backend report was sent.
- Verify history persistence and reconciliation across restarts, older
  evidence versions, malformed/partial lines and log rotation.

## Implemented in source (not VR-tested): QWERTY case-note keyboard

**Preset categories:** Mod Menu (Tag Gun, Speed Boost, Platforms, Tag All, Crasher, Mod Menu) and Racism (Slurs, Hate Speech). Selecting presets appends categorized note text, without saving or reporting automatically.

**Previous problem:** `WristMenu.OpenReviewKeyboard()` used a paginated
alphabet list. The v0.8.28 source implements an adjacent physical QWERTY
keyboard, grouped presets and a live note preview. Runtime usability is
not yet validated.

- Implemented in source: a **QWERTY keyboard panel** replacing the side page
  while editing, retaining the original wrist navigation.
- Implemented in source: multiline preview and character count, Shift,
  numbers/symbols, Space, period, tap-to-backspace and one-second hold-to-erase,
  Cancel and Done. Both Cancel and Done preserve the note.
- Provide large tactile keys and opposite-hand fingertip interaction;
  include touch debouncing, haptic feedback where supported, and safe
  positioning relative to the headset/controller without blocking gameplay.
- Keep typing responsive across supported VR setups and player scale.
  Preserve desktop keyboard input as a fallback and existing note-length
  validation (currently 140 characters) until a deliberate limit change.
- Do not clear draft notes on keyboard close, layout switch, accidental
  click, or menu reopen. Keep evidence persistence independent from the
  keyboard presentation.
- VR test QWERTY accuracy, accidental touches, legibility, panel placement,
  scaled players, and Oculus Air Link + SteamVR input.

These are a mix of source-implemented UI features and remaining in-headset
validation tasks. The keyboard is implemented but has not been VR-validated.

## Research decision (2026-12-22): mass tagging, room anomalies and attribution

**Status: research-only; not implemented and not validated against the
current Gorilla Tag game assemblies or in a controlled lobby.**

- Investigate the `Tag All` exploit family, including rapid successive
  tag requests, master-client infection-list changes, and client position
  serialization specifically addressed to the master client. An infection
  burst by itself does **not** prove an exploit; round transitions and
  other legitimate gameplay changes must be ruled out.
- When several players become infected in an implausibly short interval,
  initially record a **ROOM-WIDE ANOMALY**, not a case against any player.
  Record UTC event and receipt timestamps, room code (when actually joined),
  game mode, round phase, previous/new infection state, and each
  participating player's displayed name, stable user ID, Photon actor
  number, last known position and sample time.
- Snapshot **all room participants** and explicitly record the current
  Photon master-client identity as **context only**, not an accusation.
  Do not infer that the master initiated the anomaly simply because their
  client may apply authoritative state transitions.
- If **Player B** sends an unusual Photon event shortly before the mass
  infection, list B as a **possible lead / candidate contributor**, not
  as the confirmed cause. Preserve the observed event code, sender actor,
  timing, payload-safe metadata, relevant network context and uncertainty.
  Establish a causal relation through validated event semantics, repeated
  controlled observations and corroboration before any player-specific
  assessment. Temporal proximity alone is not attribution.
- Account for late/out-of-order network data, missed avatar updates,
  deliberate master-only serialization, round resets, mode changes,
  player joins/leaves and actor-number reuse. Never represent locally
  inferred tags as verified successful tag requests.
- Do **not** automatically report, ban, blame or mark players from these
  signals. Research should separate an **observed room outcome**, an
  **attribution hypothesis**, and an **established protocol violation**.
- Confirm whether `GorillaTagManager.ReportTag(taggedPlayer, taggingPlayer)`
  runs on ordinary remote observer clients, and whether it represents
  a proposed or accepted tag. Pixelyth's Harmony patch signature alone
  does not establish remote observability.


## OBS FPV replay capture (implemented in source December 23; untested)

The report and confirmation workflow now requests OBS Replay Buffer clips through
a localhost-only obs-websocket v5 connection and authenticated handshake when
configured. It checks that Replay Buffer is running, saves one replay per
explicit case, receives `ReplayBufferSaved`, copies the actual video into
the report folder, and writes the clip result to `Info.json` + `Index.json`.
A failed attempt is recorded as `capture_failed`, separate from the
manual report. The source connection and filesystem work occur entirely
off the VR render thread. Menu controls: **Settings > OBS Auto Clips**,
**Diagnostics > Check OBS Replay**, and **Diagnostics > OBS Clip Status**.
See [REPORTING](REPORTING.md#obs-replay-setup).

**Pending QA:** compile under actual installed game assemblies, OBS auth
and replay buffer enabled/disabled, copy/metadata failures, report and
confirmed detector workflows, actual first-person mirror selection,
performance, and success/failure UI.

## Earlier replay architecture plan (superseded by OBS implementation)

**Recorder choice update (December 23):** Prefer Medal integration if its
hotkey/capture workflow can be verified locally; retain authenticated local
OBS WebSocket as an optional fallback. No capture provider is connected yet.
The dedicated per-user report archive now reserves a suggested clip basename
but does not claim a video was created. Copy captured video into the
associated report folder without moving Medal's original or changing
MP4/MKV containers by renaming extensions.

**Goal:** Add optional first-person-view (FPV) video clips to supplement
locally recorded incidents and manual review notes. Footage is contextual
evidence, **not** automatic proof that a player cheated, and must not alter
gameplay or other players' clients.

**Phase 1: OBS integration, not an in-plugin video encoder**
- Let the user opt in to an existing OBS Studio Replay Buffer and capture
  their chosen Gorilla Tag/VR mirror POV. Choose the appropriate eye/mirror
  source in OBS and verify that overlays, hands, usernames and UI are visible
  as intended. Never imply FACM can capture an unseen remote player's POV.
- On user action (e.g., **Save Evidence Clip**) or an explicitly enabled,
  rate-limited anomaly trigger, request `SaveReplayBuffer` via a
  **localhost-only authenticated** obs-websocket connection. OBS needs to
  be running with its replay buffer active; show a friendly unavailable
  state and leave the game unaffected if not.
- Use OBS's `ReplayBufferSaved` event (savedReplayPath) to obtain the
  actual saved path; do not invent filenames or assume a save succeeded.
  Keep websocket handling, retries and metadata IO off critical Unity
  rendering/network callbacks.
- Link clip to a case or room-wide anomaly with a stable incident ID,
  UTC event time and capture time, room (if known), related user IDs,
  time-offset window, observed detector evidence, and an explicit
  attribution status such as `unverified` / `possible_lead`.
  Preserve the original JSONL incident; append a linked clip reference.
- Default to **manual clipping**. Automatic clipping is a later optional
  feature requiring debouncing, per-room cooldowns, bounded disk/RAM
  resource use and repeated-event deduplication.
- Keep everything **local-only** with no cloud upload, no in-game backend
  reports, and no remote webhook. Explain that clips can contain
  bystanders' voice chat, usernames and private room codes, and offer
  local retention limits and deletion.
- Never enable microphone/system-audio capture silently. Make audio
  opt-in and separate from the video setting, and allow the user to
  configure clip duration/resolution in OBS.
- Verify Oculus/Air Link and SteamVR mirror selection, evidence sync,
  OBS-unavailable handling, correct incident association, privacy,
  GPU encoder load, VR frametime and disk usage.

**Potential future Phase 2:** a native local capture pipeline only if OBS
integration is insufficient and benchmarks show acceptable latency and VR
headroom. Avoid CPU video encoding or synchronous screenshot/texture reads
in Unity frame/network hooks.

Reference: [OBS WebSocket v5 protocol](https://github.com/obsproject/obs-websocket/blob/master/docs/generated/protocol.md)
(`SaveReplayBuffer`, `ReplayBufferSaved`, `GetLastReplayBufferReplay`).

## In progress (v0.8.28): proximity-aware Mass Tag evidence

**Source code committed but not yet compiled or VR-tested.** This section
updates the original mass-tag research section above; the older design
decisions remain in place.

- [`Modules/MassTagObserver.cs`](../Modules/MassTagObserver.cs) observes
  Infection room snapshots at about 10 Hz, resetting on room/roster/mode
  changes and infection list reductions (possible round resets).
- [`Modules/MassTagProximityPolicy.cs`](../Modules/MassTagProximityPolicy.cs)
  treats touching-distance clusters as a possible normal chain of tags.
  At least two newly infected users without a plausible spatial connection
  to anyone already infected generate an **unverified ROOM-wide anomaly**.
  Large rig jumps, absent positions and sampling gaps suppress detections.
- [`Modules/SafetyEvidence.cs`](../Modules/SafetyEvidence.cs) writes the
  full room roster and UTC timestamp, master actor as context, user IDs,
  prior/current known poses and infection status to JSONL, readable text,
  and TSV when local evidence saving is ON. Visual alerts do not depend
  on the evidence-writing toggle.
- [`Plugin.cs`](../Plugin.cs) connects the module callback. The Safety
  menu can toggle **Mass Tag Evidence**.
- No dedicated unit tests are maintained for this prototype by maintainer
  preference. Compilation, actual game behavior and false-positive rate
  verification are deferred until the next chosen validation session.

**Tagger attribution remains unknown** unless a validated future source
gives us successful tagger/victim identity for remote player pairs.
A spatial anomaly cannot single out the room master client or a distant
player as the culprit. No automatic reports or accusations are made.

## December 23, 2026: case UX and movement/disconnect investigation

**Source-implemented, not compiled or headset-tested:**

- Report/incident case panel now refreshes live every 0.2 seconds with the
  same compact 12pt identity, AC totals, QuestScore, range, ping and FPS
  layout as Player Inspector. On room exit or disconnect, the red status
  and last known metrics remain visible. Returning from note editing keeps
  the last full snapshot.
- Removed the redundant top-level **Confirm (manual)** option, three
  "View Details/ID/Room" actions that merely repeated case-panel text,
  and Home's redundant "Hide Side Panel" entry. **Report Locally** and
  **Dismiss** retain explicit confirmation.
- Movement sampling attempts to run every VR frame (minimum 5ms gap);
  sustained excess speed now needs about **0.15 seconds**, not three spaced
  0.25s snapshots. A separate transient displacement check attempts to
  capture very brief head-position teleports, but cannot observe motion
  that never reaches other clients. This is movement evidence only.
- Disconnect observer no longer silently discards *all* departures when
  Photon event traffic or map-geometry coverage is missing. Recent visible
  rig movement is a fallback, and very recent visual presence alone is
  retained only as an **unclassified** case. No crash, shutdown or mod-menu
  verdict is inferred. Incomplete map coverage is recorded explicitly
  instead of claiming a verified absence of legal exits.

**Requested future detectors (not implemented):**

- **UnityExplorer / UnEx:** No dependable remote binary/process/plugin
  fingerprint is exposed to other players. Explore *observable behavior*
  only: impossible rig manipulation, unusual network/tag payloads, and
  independently corroborated evidence; never label UnityExplorer itself
  detected from movement or a nickname. Consider a local **UnEx suspected**
  manual note preset as separate UI polish.
- **WASD movement mods:** Investigate sustained planar translation with
  unusual head/hand relative motion and directional acceleration over
  multiple seconds, across map geometry and legitimate locomotion modes.
  Normal arm swing, moving surfaces, low-FPS tracking, emulated controls,
  accessibility tools, network smoothing and player scale are major
  confounders. Start with observer-only annotated samples, not automatic
  cheater flags.
- **Tag Gun improvement:** Correlate momentary displacements and
  server-observed tag state changes or invalid distance, with independent
  timing evidence. A local 1–2-frame teleport may be fully invisible to
  other clients, even at per-frame sampling.
- **Menu organization:** Group Player Tools, Safety and Review into clearer
  task sections, audit duplicate toggles/actions, and keep the fastest
  report workflow accessible without extra pages. Already removed the
  redundant review actions above.

**Validation targets:** In a private controlled room compare ordinary
Leave Room, abrupt app exit, lag/disconnect, menu-triggered leave, legal
map transitions, paused/stationary players, 1–2-frame teleports and extreme
normal jumps. Measure false positives and FPS cost before shipping.

## December 23: button debounce and Safety cleanup

- Normal wrist button actions: 650ms cooldown and 100ms full pointer-release debounce.
- QWERTY keyboard actions: 200ms cooldown and 40ms pointer-release debounce.
- Pointer tracking loss never rearms an action; page transitions reset the latch.
- Safety has only active evidence/alert switches. Status-only Report File Status and Departure Coverage moved to Diagnostics; anti-crash remains permanently enabled.
- Source committed, compilation and headset QA still outstanding.

## December 23: dedicated indexed local-report archive (source complete, VR untested)

- Added `Core/ReportArchive.cs`, wired from an explicit **Report Locally** decision in `Core/IncidentReviewQueue.cs`.
- Output root: `<Gorilla Tag>/Reports/Index.json` and `Reports/YYYY-MM-DD/HH/<safe-userid>/HHmmssfff_<reportid>/Info.txt` + `Info.json`.
- ISO date sorts naturally; hour is local 24-hour time. Store UTC and local offset in report details.
- Unique case folders prevent overwrite when the same user is reported twice within the hour. User-controlled notes and identifiers are sanitized for Windows file paths.
- Reports are archived by `IncidentFileWriter`'s background thread with a separate manual queue; overload of automated evidence does not silently drop explicit local reports. Index is written by same-volume atomic replacement and reconciled against saved `Info.json` on first report after launch.
- Original `BepInEx/FACM-Reports.jsonl`, `FACM-Reports.txt` and `FACM-Evidence.tsv` stay intact as legacy observation/audit streams. Old files are not migrated in this source change.
- The `suggestedClipBaseName` is metadata only; Medal capture/automatic clip association has **not** been implemented. Never create fake MKV files or relabel MP4 data as MKV.
- Pending: compile against real assemblies, in-headset manual report, verify report directories + indexed lookup + crash recovery + unusual player IDs.

## December 23: user-confirmed detector cases share the Reports archive (source, VR untested)

- Detector cases now offer **Confirm Detection** (separate from **Report Locally** and **Dismiss**), with the normal explicit YES/NO confirmation screen. Manual Report Gun selections do not show Confirm Detection.
- A confirmed detector case creates the same date/hour/user-ID/unique-case folder with `Info.txt` and `Info.json` as a manual local report and is indexed in `Reports/Index.json`.
- `decision: confirmed_by_user` identifies confirmations; `decision: reported_locally` identifies local reports. The `Index.json` includes decision for easy filtering.
- Confirming an observation does not mark the player as already reported, send a game report, or turn a heuristic into a verified cheat verdict. Dismissed and unreviewed observations do not generate archive folders.
- Capture integration remains not implemented. Both types reserve a clip filename but record `clipStatus: not_captured` until a real video is present.
- Still needs compilation and in-game verification.

## December 23: safer departure-location detection (source committed, VR untested)

- Replaced the brittle hardcoded computer/exit scene-object paths with runtime
  `GorillaComputerTerminal`, `GorillaNetworkLeaveRoomTrigger`,
  `GorillaNetworkDisconnectTrigger` and `GorillaNetworkJoinTrigger` Unity
  component discovery. Components are matched by actual runtime type, not by
  object name. Discovered locations refresh every 15 seconds.
- Increased conservative proximity exclusions to 6.5m for physical terminals
  and 5.5m for localized exit/transition trigger volumes. Last remote
  head position must still be fresh; unresolvable components report UNKNOWN.
- Removed automatically offered `POSSIBLE_MOD_MENU_EXIT` and
  `POSSIBLE_ANTI_STAFF_EXIT` cases from generic Photon leave callbacks:
  normal room exits away from computers were triggering too many false cases.
  All retained far-away departures now have cause UNKNOWN and are logged
  only when Save Local Evidence is enabled. They do not generate alerts,
  confirmed detections or reports. Verified staff timing is only context.
- Diagnostics > Departure Coverage now exposes actual component resolution
  status and counts. Next: compile with user's current game assemblies and
  verify in VR on multiple scenes; record observed terminal/trigger counts
  and manual normal-exit counterexamples.

## December 23: OBS capture source implementation

- Added `Core/ObsReplayCapture.cs` with authenticated localhost-only obs-websocket 5 JSON protocol, outputs subscription, GetReplayBufferStatus, SaveReplayBuffer and ReplayBufferSaved path event.
- Added `Core/ClipArchiveResult.cs` and writer callbacks to pass saved report records to a dedicated OBS capture worker. Video files are copied outside the Unity update loop; original OBS files remain intact.
- Existing report archive serializes Info.json/Index.json clip state updates on its single writer thread only after an actual video file is copied. Failure status persists separately from the manual report.
- User-facing settings and diagnostics added. Clip-on-decision enabled by default but will fail gracefully until OBS WebSocket authentication and Replay Buffer are configured.
- Compile/runtime/VR checks still necessary; no claim of video saved until an end-to-end headset test succeeds.

## December 23: 0.8.30 malformed GTSignalRelay flood mitigation (source, VR untested)

- User provided BepInEx logs showing severe stutter and multiple thousand
  recoveries per 6s. Finalizer-only exception recovery is not sufficient
  to protect frame time under sustained attack.
- Added short, actor+Photon-event-code-scoped quarantine to
  `GTSignalRelay.OnEvent`: eight recovered malformed exceptions in two seconds
  temporarily bypass only that handler for three seconds, then re-evaluate.
  Other actors, codes and Photon listeners keep receiving events.
- Resets quarantine state on room change; bounded to 4096 keys; reports
  actor number, code, and sampled skipped-event count. Does not claim a
  cheater ID or issue an in-game sanction.
- Throttled forwarding into SafetyEvidence to a max of 4 sampled callbacks/s
  globally to prevent evidence formatting/queue churn under flood.
- `[Protection] QuarantineMalformedSignalFloods=true` is the restart-required
  rollback switch; original finalizer recovery remains active when false.
- Corrected anti-crash log terminology: counts represent *guard interventions*,
  not necessarily unique malicious packets.
- QA: compile against exact 12/22 build, test well-behaved signals and normal
  Gorilla Tag gameplay, verify preemptive skipped-event counts under controlled
  malformed traffic, measure Unity/VR frame time, and compare with quarantine
  off. Check separate `Illegal view ID:0` and projectile-pool log spam.
