# Cases, evidence, and local reports

> **Critical distinction:** FACM records **local observations and manual assessments**. It does **not** send official Gorilla Tag reports, mark others on the network, or assert that the game's backend validated a suspicion.

[Documentation index](INDEX.md) · [Research and detection](DETECTION.md) · [Roadmap / rollback commits](ROADMAP.md)

## Code map

| Responsibility | C# source |
| --- | --- |
| Case offers, manual decisions and JSONL event serialization | [`Core/IncidentReviewQueue.cs`](../Core/IncidentReviewQueue.cs) |
| Bounded asynchronous file writing and rotation | [`Core/IncidentFileWriter.cs`](../Core/IncidentFileWriter.cs) |
| Structured observations and formatting | [`Core/LocalIncidentReports.cs`](../Core/LocalIncidentReports.cs), [`Modules/SafetyEvidence.cs`](../Modules/SafetyEvidence.cs) |
| Persisting "reported locally" user marks | [`Core/LocalUserReports.cs`](../Core/LocalUserReports.cs) |
| Case screens and the existing notes keyboard | [`WristMenu.cs`](../WristMenu.cs): `OpenReviewList`, `OpenReviewCase`, `OpenReviewKeyboard`, `OpenReviewDecision` |
| Local yellow avatar highlight and nameplate | [`Menu/FlaggedPlayerOutline.cs`](../Menu/FlaggedPlayerOutline.cs), [`Menu/PlayerNameplate.cs`](../Menu/PlayerNameplate.cs), [`Modules/PlayerNameplates.cs`](../Modules/PlayerNameplates.cs) |
| Report-gun target selection | [`Core/PlayerTargeting.cs`](../Core/PlayerTargeting.cs) |

## Current case workflow

A `MOVEMENT_ANOMALY`, `ANTICHEAT_SIGNAL` or manual gun selection can offer a **review candidate**, which is not a cheating verdict. `HOME > Incident Review` displays up to **24** pending candidates, deduplicated per player ID and kind for the running session.

The current case detail page has **Type Review Note**, **Confirm (manual)**, **Report Locally**, and **Dismiss**. Each decision goes through an independent **YES / NO** screen.

- **Confirm (manual)** currently saves `confirmed_by_user` with the note and closes the case; it does **not** apply the yellow report marking.
- **Report Locally** saves `reported_locally`, closes the case, and applies a client-local mark for that user ID.
- **Dismiss** saves `dismissed_by_user` and closes the case.
- The local text/JSON record distinguishes those decisions and sets `officialGameReportSent` to `false`.

**Important known UX problem:** Users can mistake **Confirm (manual)** for the confirmation stage of Report Locally. The roadmap calls for removing the top-level Confirm (manual) *only*; keep the Report Locally and Dismiss confirmation/cancel steps. These are **not implemented yet**.

**Case history recovery (planned):** Provide a reviewable history of previously manually confirmed records with preserved notes and identifiers; allow an explicitly confirmed **Mark Reported Locally** amendment. Append a linked audit event using the existing `reviewId`, rather than rewriting, deleting or double-counting the original JSONL. Read existing files and their `.previous` rotation when present; do not promise full history if old files are gone.

## Notes input (current vs planned)

**Current:** `WristMenu.OpenReviewKeyboard` uses a 7-buttons-per-page list of A–Z, 0–9, Space, Delete, Clear and Done. Up to **140** characters can be entered. Desktop input through `Input.inputString` is read **only when that special keyboard is open** if the legacy input path is available. Notes are isolated when switching between cases, to avoid attaching one player's note to another player.

**Planned:** Replace the paginated character list with a separately positioned, large touchable **QWERTY** keyboard, full preview, Shift/number layouts, Backspace, Space, safe Clear, Done/Cancel, and desktop fallback. Keep draft notes safe on accidental close and preserve the existing cap until deliberately changed. See [roadmap](ROADMAP.md).

## Evidence formats and privacy

| Local file | Purpose |
| --- | --- |
| `BepInEx/FACM-Reports.jsonl` | Line-delimited structured incidents and manual review events (`facm.manualReview.v1`) |
| `BepInEx/FACM-Reports.txt` | Readable companion blocks including **MANUAL REVIEW**, timestamps, player, user ID, room, reason, note and decision |
| `BepInEx/FACM-Evidence.tsv` | Tab-separated safety evidence: `UTC, Kind, UserID, Player, Reason, RoomCode` |

The evidence writer shares **one background worker** for the three formats, never writing to disk from the Unity frame thread. It caps pending lines at **512**, processes bounded batches, and rotates at **4 MiB** by copying the previous file to `<filename>.previous`. Overload may cause dropped entries, so file counts need to be interpreted as successfully written events, not all detections.

- `NETWORK_GUARD`: a local safety guard rejected or recovered from a network issue; sender identity may be unknown.
- `MOVEMENT_ANOMALY`: a non-authoritative remote position-speed heuristic, possibly influenced by legitimate physics or packet timing.
- `ANTICHEAT_SIGNAL`: `MonkeAgent.SendReport` was observed being called on this client. **Not** a backend acceptance or cheating verdict.

Each structured incident includes known identifiers, UTC time, category, attribution limitations and a local-only report status. Voice-frame counts, replay proof, repeated-byte fingerprint metrics and voice SHA-256 packet identities are **not** present unless separately implemented and validated; the older notes explicitly did not claim these existed.

### Evidence integrity (v0.8.13–v0.8.14)

The room code is captured **when the observation enters the queue**, not at eventual write time. This prevents an asynchronous writer from assigning a case to a subsequent room. The network hook uses cached room data rather than dereferencing Photon/Unity objects off-thread.

Older five-column TSV evidence files are migrated to the six-column `RoomCode` format in the writer, one time. JSONL records already include a room field. Recent-room counts are **last observed** unless actually present in the room. See [rooms](ROOMS.md).

### Readable reports (v0.8.19)

Readable `FACM-Reports.txt` blocks are written alongside structured logs for newly recorded incidents and explicit manual decisions. Older records are not retroactively rewritten. Rollback to before readable-report generation: `fa202228e06a618cf7039ed5524b2a08103a3457`.

### Local report markers (v0.8.10)

Manual marks persist up to **128 user IDs** under BepInEx `[LocalReports] ReportedUserIds`. A marked player's avatar may receive **yellow outline** and **YOU REPORTED THIS USER** nameplate text when the local options are enabled, overriding the red observed-AC appearance. The client does not transmit these marks to other players. Outline work is constrained to appropriate targets, with mesh update limits around 30 Hz.

The report gun creates a `MANUAL_SELECTION` draft. Selecting a player through the gun **does not** send a game report. Use the official in-game reporting interface separately when appropriate.

## Performance and old version notes

- In v0.8.3, line-of-sight checks on nameplates became cached for roughly **100–150 ms**, and anti-crash log summaries were reduced to once per six seconds.
- The hang watchdog is a diagnostic-only option, normally off, toggled via `[Diagnostics] EnableHangWatchdog`.
- In v0.8.4, `[Evidence] SaveLocalEvidence` was **off by default** for a controlled A/B stutter investigation and controlled the automatic TSV/JSONL capture. This historical setting is not a promise about a newer user's generated config: inspect runtime settings before claiming current defaults.
- Explicit manual reviews are independently written even when automatic evidence recording is off.
- Files contain personal IDs and potentially private room codes. **Keep logs private or redact before sharing.**

## Verification checklist

Rebuild against current Gorilla Tag assemblies; check review paths, note isolation, confirmation semantics, local persistence across rooms/restarts, rotation, corrupted/partial lines, correct subject IDs and no server submission. Verify old confirmed-case recovery against existing `FACM-Reports.jsonl` when implemented.
