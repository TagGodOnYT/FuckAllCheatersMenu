# FACM v0.8.19: readable incident reports

FACM now writes a human-readable companion file at `BepInEx/FACM-Reports.txt` whenever automatic evidence saving is ON, or when you explicitly save a manual review.

Each event is a separated text block with a labeled time, player, user ID, room code, detector, evidence, optional peak speed, limitations, and whether a game report was sent. A manual review uses a distinct **MANUAL REVIEW** header and accurately says **CONFIRMED BY USER**, **DISMISSED BY USER**, or **REPORTED LOCALLY**. No server determination is implied.

Existing TSV (`FACM-Evidence.tsv`) and JSONL (`FACM-Reports.jsonl`) still work for exporting or programmatic parsing. Reports.txt is batched and rotated by the *same background writer* (4 MiB threshold), so no additional main-thread disk writes or new periodic polling. Old records are not rewritten; only new records receive the readable companion. Files contain player IDs and room codes and should not be posted publicly without review.

Rollback point: `fa202228e06a618cf7039ed5524b2a08103a3457`.
