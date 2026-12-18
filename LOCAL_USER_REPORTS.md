# FACM Local User Reports (v0.8.10)

A player selected with the Report Gun, or detected by the movement / anti-cheat observer, can be opened through the Incident Review menu. Choose **Report Locally** and confirm in the second YES/NO screen to store a manual local report. This is *not* a Gorilla Tag report and does not transmit anything to other players.

Local marks are persisted by player ID in the BepInEx config under `[LocalReports] ReportedUserIds` (up to 128 IDs), and the review record is appended to `FACM-Reports.jsonl` through the existing writer. On future encounters, a locally reported player receives a **yellow outlined avatar** (when `Player Inspector > Local Yellow ESP` is ON) and a nameplate badge: **YOU REPORTED THIS USER**. This takes priority over the red anti-cheat observer styling. The badge is local-only. You may clear all marks with the two-step Player Tools actions.

Automatic movement detection and ordinary `MonkeAgent.SendReport` observations do not mark users without an explicit local report. No backend submissions are made. Outline generation is limited to reported or AC-observed players and mesh bakes are capped at 30 Hz.
