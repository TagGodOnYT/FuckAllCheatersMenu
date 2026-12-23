# Cases, evidence, and local reports

> **Critical distinction:** FACM records **local observations and manual assessments**. It does **not** send official Gorilla Tag reports, mark others on the network, or assert that the game's backend validated a suspicion.

[Documentation index](INDEX.md) · [Research and detection](DETECTION.md) · [Roadmap / rollback commits](ROADMAP.md)

## Code map

| Responsibility | C# source |
| --- | --- |
| Case offers, manual decisions and JSONL event serialization | [`Core/IncidentReviewQueue.cs`](../Core/IncidentReviewQueue.cs) |
| Bounded asynchronous file writing and rotation | [`Core/IncidentFileWriter.cs`](../Core/IncidentFileWriter.cs) |
| Per-user report folders and search index | [`Core/ReportArchive.cs`](../Core/ReportArchive.cs) |
| OBS WebSocket replay capture and separate video-copy thread | [`Core/ObsReplayCapture.cs`](../Core/ObsReplayCapture.cs), [`Core/ClipArchiveResult.cs`](../Core/ClipArchiveResult.cs) |
| Structured observations and formatting | [`Core/LocalIncidentReports.cs`](../Core/LocalIncidentReports.cs), [`Modules/SafetyEvidence.cs`](../Modules/SafetyEvidence.cs) |
| Persisting "reported locally" user marks | [`Core/LocalUserReports.cs`](../Core/LocalUserReports.cs) |
| Case screens and the existing notes keyboard | [`WristMenu.cs`](../WristMenu.cs): `OpenReviewList`, `OpenReviewCase`, `OpenReviewKeyboard`, `OpenReviewDecision` |
| Local yellow avatar highlight and nameplate | [`Menu/FlaggedPlayerOutline.cs`](../Menu/FlaggedPlayerOutline.cs), [`Menu/PlayerNameplate.cs`](../Menu/PlayerNameplate.cs), [`Modules/PlayerNameplates.cs`](../Modules/PlayerNameplates.cs) |
| Report-gun target selection | [`Core/PlayerTargeting.cs`](../Core/PlayerTargeting.cs) |

## Current case workflow

A `MOVEMENT_ANOMALY`, `ANTICHEAT_SIGNAL` or manual gun selection can offer a **review candidate**, which is not a cheating verdict. `HOME > Incident Review` displays up to **24** pending candidates, deduplicated per player ID and kind for the running session.

The case detail page has **Type Review Note**, **Report Locally**, and **Dismiss**. Detector-generated cases (but not manual Report Gun selections) additionally have **Confirm Detection**. Decisions use independent **YES / NO** confirmation.

- **Confirm Detection** saves `confirmed_by_user`, and queues a dedicated report folder. It records a **user's reviewed assessment**, not an independent or backend-verified cheating verdict. It does **not** apply the local reported-player mark.
- **Report Locally** saves `reported_locally`, queues the same type of report folder, and applies the existing local-only reported-player marker.
- **Dismiss** saves `dismissed_by_user` in the existing review audit log, without creating a dedicated folder.
- Unconfirmed automatic detections remain in the existing observation logs, not the dedicated archive.
- All decisions keep `officialGameReportSent` at `false`.

**Case history recovery (planned):** Provide a reviewable history of previously manually confirmed records with preserved notes and identifiers; allow an explicitly confirmed **Mark Reported Locally** amendment. Append a linked audit event using the existing `reviewId`, rather than rewriting, deleting or double-counting the original JSONL. Read existing files and their `.previous` rotation when present; do not promise full history if old files are gone.

## Notes input (current vs planned)

**Current:** `WristMenu.OpenReviewKeyboard` is a touchable **QWERTY** keyboard with Shift, number/symbol layouts, presets, live preview, tap-delete and a one-second hold-to-clear. Notes are limited to **140** characters. Optional desktop input is read only while the note editor is open. Drafts are kept distinct per case. See [VR UI](VR_UI.md).

## Dedicated Reports folder (source implementation, December 23, 2026)

Each explicit **Report Locally** or **Confirm Detection** decision creates a unique folder under
`<Gorilla Tag game root>/Reports` using **local** calendar date and 24-hour
hour (`YYYY-MM-DD/HH`). `Index.json` lists every archived user ID, report
ID, room code, reason, **decision** (`reported_locally` or
`confirmed_by_user`), UTC timestamp, and a path relative to `Reports`.
Each folder contains `Info.txt` (quick human review) and `Info.json`
(original identifiers, user note, detection time, decision, local timestamp
with time-zone offset and UTC timestamp). The extra case folder means multiple
reports against the same user in the same hour **never overwrite each other**.

Example:

```text
Gorilla Tag/
└── Reports/
    ├── Index.json
    └── 2026-12-23/
        └── 12/
            └── USERID123/
                └── 120801123_abcdef123456/
                    ├── Info.txt
                    └── Info.json
```

The archive shares the existing background writer but uses its own
non-dropping queue for **explicit manual reports and user-confirmed detections**. All disk access, archive
creation, and atomic `Index.json` replacement occur off Unity's render
thread. The index can be reconstructed from per-report `Info.json` files
if missing or malformed. Old `BepInEx/FACM-Reports.*` files are **not moved,
deleted or imported**. Ordinary unconfirmed detector observations and dismissals do not
create user folders. Report and confirmed-detection folders are created
independently of the Save Local Evidence toggle.

**Video status (OBS implementation, December 23):** A confirmed detector
or `Report Locally` event creates the report folder first. The separate OBS
worker connects to `ws://127.0.0.1:4455` (configurable local port), identifies
against obs-websocket v5 with password authentication if required, checks
`GetReplayBufferStatus`, requests `SaveReplayBuffer`, and listens for
`ReplayBufferSaved` to obtain OBS's actual file path. It copies the completed
video **without removing the OBS original** into the case folder, named
`USERID_YYYYMMDD_HHMMSS_note` plus the **real** extension; it never
converts a container by renaming it. The existing background archive writer
then updates `Info.json`, `Info.txt` and `Index.json` with `clipStatus:
saved` and the real local filename. Failures set `clipStatus:
capture_failed` and `clipError` without undoing the report. Visible HUD notifications and the Diagnostics status reflect completion only
after the archive update. An **OBS CLIP REQUESTED** notification appears
when capture is queued; **OBS CLIP SAVED** appears only after a real video
was copied and the JSON index updated. **OBS CLIP FAILED** explains the
failure. These explicit-action notices can display even with passive
VR Safety Alerts disabled.

### OBS replay setup

1. Install **OBS Studio 28+** (obs-websocket v5 is bundled).
2. In OBS open **Tools > WebSocket Server Settings** and enable the server;
   keep its password protection enabled and note the port (default **4455**).
3. Start **Replay Buffer** in OBS. Capture the Gorilla Tag VR mirror / desired
   eye and any audio sources intentionally, not by FACM.
4. In `BepInEx/config/com.nexa.fuckallcheatersmenu.cfg`, set:
   `[OBS] WebSocketPort = 4455`, `ClipOnManualDecision = true`, and
   `WebSocketPassword = ...`; alternatively use the
   `FACM_OBS_PASSWORD` environment variable instead of placing the secret
   in a plaintext config file.
5. In FACM select **Diagnostics > Check OBS Replay** to verify connection
   and that OBS Replay Buffer is running. This test does not save video.
6. Confirm a report or detection. Expect **OBS CLIP SAVED** or
   **OBS CLIP FAILED** and check its individual `Info.json` record.

FACM neither starts OBS/Replays automatically nor changes OBS audio, video,
duration, or source settings. It never uploads evidence and does not send
Gorilla Tag reports. It uses only a local WebSocket URL; credentials should
not be included in logs or shared config files. Each replay request uses a
bounded queue and 16-second connection/request timeout; the resulting video
copy happens off Unity's render thread. The archive and index update are
also off-thread. The feature is **source-committed, not yet compile-tested
or verified in headset**.

## Evidence formats and privacy

| Local file | Purpose |
| --- | --- |
| `Reports/Index.json` (game root) | JSON index of reported users and user-confirmed detections, their decisions, report IDs, and relative folder locations |
| `Reports/YYYY-MM-DD/HH/UserID/HHmmssfff_ReportID/Info.txt` | Human-readable individual local report or confirmed-detection assessment |
| `Reports/YYYY-MM-DD/HH/UserID/HHmmssfff_ReportID/Info.json` | Machine-readable individual local report (`facm.localReport.v1`) |
| `BepInEx/FACM-Reports.jsonl` | Existing line-delimited observations and manual review audit events (`facm.manualReview.v1`) |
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
