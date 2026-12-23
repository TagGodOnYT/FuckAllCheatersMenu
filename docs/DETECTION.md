## December 23: v0.8.30 malformed-signal flood preemption (source only)

A real BepInEx 0.8.29 log showed 12 periodic AntiCrash summaries
totaling 57,428 **guard interventions**, many with the latest method
`GTSignalRelay.OnEvent (invalid remote signal)`, alongside repeated
`ArcadeMachineInputChannel` illegal Photon view ID errors. These counters
were reset at each six-second log interval and are *not* authoritative
unique packet counts; the guards also count other protective interventions.
The user reported severe lag despite remaining connected. The previous
`GTSignalRelay.OnEvent` guard used only a Harmony **finalizer**, meaning
the handler could throw thousands of costly managed exceptions before
FACM recovered. Recovering exceptions alone cannot guarantee steady VR FPS.

**New mitigation:** A Harmony **prefix** tracks a bounded per-actor and
per-Photon-event-code malformed-exception rate. After **8 actual
malformed-data exceptions in 2 seconds** for the same actor and event
code, FACM locally skips only `GTSignalRelay.OnEvent` for that
actor+code for **3 seconds**. It then resumes normal processing and
reassesses. Other event codes, other actors, other Photon listeners
and normal game state are unaffected by the targeted prefix. Resets
on room changes; no remote kick, ban, or accusation is generated.
Logging summarizes locally skipped events in six-second windows, and
quarantine announcements show the actor number and event code,
**not** an invented user ID. Entry count is bounded.

In addition, forwarding unsafe-network callbacks to the evidence
queue is capped to four times per second globally, avoiding thousands
of per-event queued observations when a sender floods. This limits
evidence sampling and is not suitable for exact per-sender packet counts.

**Rollback safety:** `[Protection] QuarantineMalformedSignalFloods`
defaults to true. Set false in `BepInEx/config/com.nexa.fuckallcheatersmenu.cfg`
and restart to disable preemptive quarantine while leaving existing
finalizer recovery and other guards active.

**Limitations:** Not an authoritative anti-cheat attribution. A game
bug that repeatedly throws only for a particular actor+code can also
trigger this short quarantine. It may temporarily suppress legitimate
GTSignalRelay behavior for that actor+code. Validation is required
in VR during normal events and controlled malformed-message tests.
It does not solve unrelated Unity logging storms, other game callbacks
processing the same Photon events, GPU stalls, or network bandwidth
congestion.

## December 23: terminal-component discovery and false-positive correction (source only)

**Why:** The previous `DepartureLocationPolicy` relied on exact scene paths,
and the previous observer treated departures away from known computers as
`POSSIBLE_MOD_MENU_EXIT` or `POSSIBLE_ANTI_STAFF_EXIT`. These are not
reliable cheating indicators: a normal menu exit, game close, network
disconnect, or headset power loss can happen **anywhere**. This was
causing excessive review flags.

**New read-only approach:** Every 15 seconds or on room change, find
active Unity components by exact classes from `Assembly-CSharp.dll`:

- `GorillaComputerTerminal` for the physical computer terminal transform
  (not the possibly distant `GorillaComputer` manager pivot).
- `GorillaNetworkLeaveRoomTrigger` and
  `GorillaNetworkDisconnectTrigger` for actual leave/disconnect triggers.
- `GorillaNetworkJoinTrigger` for other legitimate room transitions.

Only enabled, active, localized trigger colliders count; evaluate the
remote rig's **last sampled head position**, not the transform of a
whole map root. Use 6.5m tolerance near a terminal, 5.5m near a trigger,
and suppress near-terminal/near-trigger departures.

**Conservative classification:** Any other observed departure has
`UNCLASSIFIED_DEPARTURE` with unknown cause, regardless of staff timing,
location coverage, or remote state freshness. It does **not** create an
Incident Review case, a VR suspicion notification, a locally reported
marker, or an official game report. When Save Local Evidence is enabled,
the observer still records diagnostic JSONL/text/TSV with approximate
distance, component discovery counts, last remote pose age, network
activity caveats, and staff timing (context, not attribution).

`Diagnostics > Departure Coverage` now shows discovered terminal/exit
counts and whether those component types resolved. This is source-only
and should be tested against the actual loaded scene. There is no
authoritative remote client exit-reason signal in this implementation.

# Detection, anti-crash, and research

> **Scope:** FACM is a client-side evidence and defensive utility, not a server anti-cheat. Detectors produce observations for review, not validated verdicts. Build and VR testing against the installed Gorilla Tag version remain required.

[Documentation index](INDEX.md) · [Full roadmap and rollback history](ROADMAP.md) · [Case and evidence handling](REPORTING.md)

## Current source map

| Area | Implementation |
| --- | --- |
| Locally observed anti-cheat calls | [`Modules/AntiCheatMonitor.cs`](../Modules/AntiCheatMonitor.cs) |
| Movement observation | [`Modules/MovementSpeedPolicy.cs`](../Modules/MovementSpeedPolicy.cs), [`Modules/SafetyEvidence.cs`](../Modules/SafetyEvidence.cs) |
| Network/crash defenses | [`Modules/AntiCrash.cs`](../Modules/AntiCrash.cs), [`Modules/AntiCrashAdditional.cs`](../Modules/AntiCrashAdditional.cs), [`Modules/AntiCrashArcadeRpc.cs`](../Modules/AntiCrashArcadeRpc.cs) |
| Audio and stall safeguards | [`Modules/AudioMemoryGuard.cs`](../Modules/AudioMemoryGuard.cs), [`Modules/HangWatchdog.cs`](../Modules/HangWatchdog.cs) |
| Recording and reviewing observations | [`Core/IncidentFileWriter.cs`](../Core/IncidentFileWriter.cs), [`Core/IncidentReviewQueue.cs`](../Core/IncidentReviewQueue.cs) |
| Focused guard tests | [`Tests/Program.cs`](../Tests/Program.cs) |

## Current movement heuristic (v0.8.21–0.8.22)

Research used a decompiled `Industry-Gtag/GTFiles` snapshot at `25717d0401f756f9a8a2beee190b7f01ee29f5b5`, including `GorillaTagManager.LocalPlayerSpeed`, `InterpolatedInfectedJumpSpeed`, and `GTPlayer` jump/moving surface logic. Those findings are **not** a guarantee of current game-build limits.

- Sample remote *head* position every **0.25 s**; compute **horizontal (X/Z)** distance over time, not full 3D displacement.
- Discard downward-moving samples of at least **2.5 m/s**, invalid frames, and stale samples. A downward/failing sample resets the streak.
- Apply the rule only to recognized vanilla Tag/Infection or Casual mechanics; skip custom/unknown modes, Hunt, Paintbrawl, and special movement modes.
- Reference normal players' runtime `slowJumpLimit`, and Rock Monkey's conservative allowance `max(fastJumpLimit, slowJumpLimit * 3)`. The **3x** figure is a safety allowance, not independently verified current-build physics.
- Use infected interpolation `lerp(slowJumpLimit, fastJumpLimit, (participating - infected) / (participating - 1))` with appropriate edge handling.
- Flag heuristic horizontal excess above `max(20, 2.75 * roleLaunchReference + 4)` m/s only after **three consecutive samples**, with **60 s** per-user cooldown. With reference 6.5 m/s: about **21.9 m/s** normal or **57.6 m/s** Rock (as examples, not universal speed limits).
- Role changes reset the streak. This intentionally sacrifices recall to avoid accusing legitimate players.

**Known limitations:** Mountains slides, moving surfaces, ziplines, water, teleports, interpolation and bursts of packet delivery can still cause false positives. The commonly cited 6.5 m/s value is a jump-launch cap seen in one reset path, **not** a verified universal world-space maximum.

**Regression checkpoints:** `f69ced4338df5e1ab2ef7702b3848f4c1e36764d` (pre-contextual change), `de5eefafa1988b7674e3c3baf6476ff8ec1f211f` (before Casual support).

## Locally observed game's anti-cheat calls (v0.8.18)

The Harmony postfix on `MonkeAgent.SendReport` observes **method calls on this client**, not an authoritative anti-cheat total, remote server acceptance or confirmed malicious behavior.

- First observation of a player's reported ID establishes a baseline only.
- Non-QuestScore reasons retain the original per-player baseline and 15-second review-signal throttle.
- UpdateQuestScore now uses a separate counter per player and per room. The first three observed SendReport calls mentioning that reason do not create review cases. The fourth and later calls may create review candidates, with their own 15-second throttle.
- The general AC count shown on nameplates still counts *all* observed non-filtered SendReport calls. QuestScore review counts are separate, and neither measures underlying RPC calls.
- Repainting a UI or reading an unchanged count does not create another incident.
- This logic is independent from movement evidence. A menu modifying report dispatch could cause a call without the intended backend transmission.

**Rollback:** `72f344eb7b486903d972ca2f43b4f9960d728d91`.

## AC report reason tuning (2026-12-22)

**Local observation policy change:** `SetOwnershipFromMasterClient` report
reasons were generating frequent false positives in the maintainer's in-game
reviews. FACM now ignores those reasons in **its own** `AntiCheatMonitor`
player indicator/count and any derived local review-case creation. Filtering
occurs after the original `MonkeAgent.SendReport` method returns; it does
**not** prevent, patch, or alter the game's original reporting, RPC handling,
ownership changes, or anti-crash defenses. Historical logs and user-written
case notes are preserved.

`UpdateQuestScore` remains enabled, with a review threshold of **4 local
SendReport observations mentioning that reason** in the same room. This is
based on the maintainer's field observation, not independently validated as
an actual RPC count or definitive proof of cheating. Historical logs and
manual review decisions remain unchanged. Continue validating against
legitimate traffic and corroborating with in-game evidence.

**Code:** [`Modules/AntiCheatMonitor.cs`](../Modules/AntiCheatMonitor.cs).
**Scope:** future local observations only; existing JSONL and manual
review history are not retroactively deleted or reclassified.

## Mass tagging: proximity-aware room anomaly prototype (v0.8.28 development)

**Implemented in source, NOT compiled or VR-validated:** 
[`Modules/MassTagObserver.cs`](../Modules/MassTagObserver.cs),
[`Modules/MassTagProximityPolicy.cs`](../Modules/MassTagProximityPolicy.cs),
[`Modules/SafetyEvidence.cs`](../Modules/SafetyEvidence.cs).
The plugin's published version remains **0.8.27** until a tested release.

**Observation logic:** Passive checks in *classic Infection only* sample about every
100 ms and capture the infection list, the Photon room roster, and positions
from locally observed VRRigs (using the local body position for the user's own
rig). A per-session baseline is reset on room/game-manager changes, unknown
or altered rosters, decreased infection sets and sampling interruptions.
Position jumps over **4 m** between samples, missing poses, or missing initial
infected players make proximity evidence inconclusive, so no anomaly is raised.

For at least **two new infections in the same observation**, treat new players
as a group. Starting from previously infected players, follow possible
contact links within a deliberately generous **6 m** allowance at either
the old or new snapshot. If a previously infected player is near one person
and that person is near two friends, the connected group is **explainable**
and does not trigger this detector. Only **at least two new infections with
no proximity path** to the existing infected group trigger an **UNVERIFIED
ROOM_MASS_TAG_ANOMALY**. Events have a **45-second cooldown per room session**.

This is **not** the game's actual tag collision range, a proven game-network
event, or a reliable way to name the tagger. It is a deliberately
false-positive-averse heuristic. A player standing far from newly tagged
players is NOT automatically named as responsible.

**When `Safety > Save Local Evidence` is ON**, the shared background writer
records `facm.roomAnomaly.v1` JSONL and companion readable/TSV logs containing
the room code, time, all room player names/IDs/actor numbers, current/previous
positions when available, infection flags, distant cases, and the current
master client **as context only**. Visual alerts are enabled independently.
No game report, punishment, remote RPC, or local per-player yellow/red
mark is generated by this detector.

**Known blind spots:** Tag requests and official tagger attribution are not
observable through infection-list differences alone. Legitimate round
transitions, positions interpolated from late packets, game mechanics,
high-speed movement, and incomplete sampling can affect spatial inferences.
Infection state may be updated before or after the networked avatar pose
visible to this client. The design therefore suppresses many uncertain
situations and may miss real cheating.

**Validation status:** No unit tests are maintained for this prototype by maintainer preference. Building against current Gorilla Tag DLLs and in-headset observation are deferred. No runtime success is claimed here.

### Original Tag All research



The studied third-party Pixelyth menu includes multiple Tag All paths: a master-client branch changing the infection list; a regular branch moving a networked rig to targets before requesting tags; and an instant branch sending targeted rig positions to the master client. Source: [Pixelyth Advantages.cs](https://github.com/PixelCattt/Pixelyth-Menu/blob/master/Mods/Advantages.cs). This is **source inspection**, not runtime validation, and does not prove what ordinary observers see.

**Decision:** An unusually rapid set of infection transitions without a verified legal round-state explanation becomes a **room-wide anomaly**, not an accusation.

Capture an immutable snapshot at observation time:

1. Actually joined room code, UTC send/receive or observation time, map, mode, round phase, infection state before and after.
2. **All** room participants with displayed names, stable user IDs, actor numbers, last-known positions and sample times; actor numbers are session-local and reusable.
3. Master-client identity **for context only**. The master being present or applying state does not identify the instigator.
4. Any related Photon event's sender actor, code, time and safe contextual metadata, with uncertainty and visibility limitations.

If **Player B sent an unusual event shortly before the anomaly**, store **"possible lead: Player B"**, *not* "Player B caused it." Require understanding of the event's allowed semantics and authority, independent corroboration, and controlled reproduction before a player-specific conclusion. Temporal correlation is not causation. Missing/out-of-order packets, master-only position updates, legitimate round changes, transitions and joins/leaves must be excluded.

**Open verification:** Does `GorillaTagManager.ReportTag(taggedPlayer, taggingPlayer)` run on ordinary clients observing two other players? Is it pre-request or post-accepted-tag? Its existence in a third-party Harmony patch is not sufficient evidence of either.

## Research: Ghost Mode and serialization (not implemented)

[Pixelyth `Movement.Ghost()`](https://github.com/PixelCattt/Pixelyth-Menu/blob/master/Mods/Movement.cs) disables `VRRig.LocalRig.enabled`. [Pixelyth `SerializePatch`](https://github.com/PixelCattt/Pixelyth-Menu/blob/master/Patches/Menu/SerializePatch.cs) can suppress `PhotonNetwork.RunViewUpdate` via a Harmony Prefix. Other mods use custom serialization, so no normal update does **not** imply no network traffic.

Distinguish **no visible movement** from **no new serialized rig state**. A player can stand perfectly still while continuing to send valid pose updates. A frozen rig can also result from an application stall, headset interruption, lost/reordered packets or delayed serialization. One second is a research observation window, **not** proof of ghost mode or 1,000 ms ping. Correlate updates with independent, successfully processed game interactions, and validate in consenting private test rooms.

## December 23 observer refinements (source only)

The latest disconnect implementation accepts **recent PUN state events**
or **recent changes to the sampled remote rig pose** as activity. When
neither exists, a visible remote rig immediately before leaving can
produce only an **UNCLASSIFIED_DEPARTURE** review case, not a mod-menu
or anti-staff claim. Likewise, unknown map exit/computer coverage produces
an unclassified review case rather than being silently discarded or
mistaken for a verified absence of legal exits. Players marked inactive
and departures with neither recent pose nor recent state are ignored.
This is still not a proof of crash-free departure.

The movement observer now samples once per rendered frame when possible
(5ms minimum gap) and checks 0.15 seconds of sustained excess speed.
A separate single-interval check flags horizontal displacement of at
least 2 meters at over 70 m/s or triple the movement allowance,
whichever is greater. Legal map teleports, lag and network interpolation
remain potential counterexamples. Every finding is **unverified**.

## Proximity-aware departures and staff arrival (v0.8.28, source only)

The `DisconnectObserver` passively watches incoming Photon RPC (200) and
serialized state (201/206) events, but only considers a player who:

1. Had at least six consecutive timely state events and a last state
   observation within 0.75 seconds before `OnPlayerLeftRoom`.
2. Was not reported by Photon as inactive (possible timeout/connection loss).
3. Had a remote VRRig head position sampled within the preceding 1 second.
4. Was not within **4.5 m of a known join/transition trigger collider** or
   **5.5 m of a recognized physical computer**.
5. Was observed in a scene where FACM resolved at least one eligible exit
   trigger **and** computer. Missing location coverage suppresses flags.

FACM samples remote positions around every 0.2 seconds using the existing
rig cache, and scans known game join/zone trigger roots and physical
computer objects at most every 15 seconds. This is not a full map coverage
oracle; additional legitimate exits, teleports, and game transitions might
exist beyond the discovered objects. Stalled/silent departures, missing
poses, and near-exit departures are ignored.

A qualifying departure creates an **unverified manual review candidate**
`POSSIBLE_MOD_MENU_EXIT`, plus an informational local VR alert. If a
**locally trusted staff account ID joined within 10 seconds** before
the departure and is still present, it instead creates
`POSSIBLE_ANTI_STAFF_EXIT`. This is a timing correlation, not proof that
the departing player saw the moderator or invoked an anti-staff feature.

Staff IDs are **not** inferred from names, cosmetics, or undocumented
remote calls. Add independently verified player IDs to the comma-separated
`[Safety] VerifiedStaffUserIds` config; it defaults to empty and is loaded
on restart. Unless populated, the anti-staff branch **will not fire**.
The Safety > Departure Coverage menu action displays the number of located
exit triggers, computers, and trusted IDs for troubleshooting.

With Save Local Evidence enabled, the bounded writer records a
`facm.playerDeparture.v1` JSONL entry, readable text and TSV including
room/player/actor, last head position and pose age, arrival timestamp
offset and staff ID if applicable, last RPC/state gaps, discovered trigger
counts, distances, and unknown-cause caveat. Otherwise local review
candidates still appear, but no new departure evidence file is written.

**No automatic in-game report, sanction, guilty marker or confirmed
cheating verdict.** A normal exit away from the computer may look the
same as a mod-menu exit. Crash, shutdown, and network conditions cannot be
proven or ruled out solely from observed inbound packets. This version
has not been compiled or tested in VR; known scene paths may change.

## Remaining research: distinguishing anti-staff / anti-report from normal exits

Pixelyth's [`Safety.cs`](https://github.com/PixelCattt/Pixelyth-Menu/blob/master/Mods/Safety.cs) shows anti-moderator cosmetics checks and anti-report button-hand proximity checks followed by a room exit. FACM now implements **locally trusted staff-arrival timing** and **scene-proximity context**, but has **not** implemented report-button proximity checks, an authoritative staff roster, or an ability to distinguish normal exits from mod-menu exits. Players can quit, move through map portals, lose connectivity or leave away from GorillaComputer.

Record room membership timestamps, last known sampled positions (rig may disappear before leave notification), known legal transitions and the observed trigger. **Do not** call distance from the computer proof of cheating. Verify staff identity rather than trusting cosmetic claims alone.

## Future research

Photon custom-property baseline and known-mod *indicators* (spoofable and often voluntary); unauthorized event/object manipulation; spoofed rigs and missing scoreboard entries; scale/long-arms rules; voice anomaly protections; and flight/platform observations. No automatic reports, punishments, or guilty verdicts are justified by these speculative signals.

## Test requirements

Use the actual installed game assemblies and consenting test rooms. Record counterexamples for legal movement, packet loss and stalls, headsets with altered scale, infection resets, players joining/leaving, and round transitions. Measure false-positive rates before enabling any proposed automatic candidate generation.
