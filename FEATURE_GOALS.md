# FACM Feature Roadmap and Rollback Checkpoints

**Baseline before new features:** `4c19ce4636966e75d1c0cb29880b44b6c8c0072b` (v0.8.5).

Each feature gets its own Git commit on master, keeping a known-good rollback point before it. GitHub commits reflect source changes, **not in-game verification**.

| Order | Goal | Requirements | Pre-feature rollback point |
|---|---|---|---|
| 1 | Room code in evidence records | Keep the room code from the observed event in TSV and JSONL; do not invent attribution | v0.8.5 |
| 2 | Local incident review subpage | Queue movement and game anti-cheat signals, open review page, manual confirm/dismiss and enter a note using VR wrist keys | v0.8.6 |
| 3 | Profile Gun | Explicit aim/trigger selects nearby visible remote rig; show known name, player ID and room in a panel beside wrist menu | Review-subpage commit |
| 4 | Report Gun | Aim/trigger preselects a player for a local review; confirmation is required, no automated/spam report submission | Profile-Gun commit |
| 5 | Recent Rooms | Keep bounded locally visited room codes; list recent codes and last-known populations; explicit quick rejoin | Report-Gun commit |
| 6 | Population & room existence | Show verified count when available; unknown otherwise; only prune room after authoritative nonexistence result, never merely because private/unlisted | Recent-Rooms commit |

## Safety and performance constraints

- Anti-crash guards must remain enabled and no new continuous reflection scans or high-frequency disk IO should be introduced.
- Network reports are **not** sent by the review UI or Report Gun. `confirmed_by_user` is a local assessment, not evidence that a server or moderator confirmed cheating.
- No private-room enumeration; only rooms the player actually joined are eligible for the history.
- Do not auto-join or automatically send a report based on detections.
- Records stay on the user's machine. Player IDs and room codes are private and should be redacted before sharing.
- Compile against the user's actual Gorilla Tag managed assemblies and test in VR before declaring a build verified.

## Rollback

For a single feature commit `<sha>`, run `git revert <sha>` (on a clean working tree). This preserves history and minimizes impact on earlier independent features. When later commits depend on that feature, revert the dependent commits **in reverse order**. Avoid `reset --hard` on shared history.


## Added after initial plan

7. Local user reports: manual-only `Report Locally` decision, persisted reported IDs, yellow ESP outlines and `YOU REPORTED THIS USER` nameplate tag. Distinct from automatic anti-cheat signals and not sent to the game.

Checkpoint v0.8.11: Recent-room **history and last-known counts**, using only rooms the player joined. Quick join and authoritative existence handling are separate following checkpoints; old population snapshots are never shown as live.

Checkpoint v0.8.12: opt-in strict quick join via the normal game flow, with a scoped no-create fallback guard. Missing rooms are removed only after matching NotFound replies from all configured regions; uncertain failures keep the history entry.

Checkpoint v0.8.13: integrity fixes: snapshots of room code are captured when a safety observation is enqueued (even if processed after switching rooms); legacy five-column TSV logs migrate to six-column headers on the background writer; last-observed room population persists when leaving a room.
