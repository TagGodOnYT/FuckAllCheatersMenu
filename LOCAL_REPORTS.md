# FACM local metadata reports (v0.8.1)

Structured incidents are queued in memory and written by a bounded background worker, not Unity's update thread. A per-subject cooldown reduces duplicate anti-cheat observations. Structured incidents are written to Gorilla Tag/BepInEx/FACM-Reports.jsonl.
Each line is an independent JSON object. When the file grows beyond 4 MiB,
the previous file is copied to FACM-Reports.jsonl.previous.

Existing FACM-Evidence.tsv recording remains unchanged and independent.

Three supported kinds:

- NETWORK_GUARD: actual local safety guard rejection/recovery. A user ID is
  included only if the guard knows it; voice event attribution may be unknown.
- MOVEMENT_ANOMALY: a heuristic for repeated extreme remote head speeds.
  Peak measured speed and detection parameters are included, but normal
  physics, teleportation, and synchronization issues are possible.
- ANTICHEAT_SIGNAL: the game's MonkeAgent.SendReport was called, which
  is NOT proof of Photon dispatch, backend acceptance, or cheating.

All incidents have a UTC timestamp, incident ID, category, detector, known
subject, reason, attribution, limitations, and local-only submission status.

The Safety menu has Save JSON Reports (on by default) and Report File Status.
No reports are sent to PlayFab, Another Axiom, Gorilla Tag, or other services.

Voice frame counts, repeated-byte pattern hashes, SHA-256 voice fingerprints,
packet replay detection and backend report submissions are NOT implemented.
The system never invents those measurements.

Player IDs and names may be sensitive. Keep logs private and redact before
sharing. No test or synthetic incident records are generated.

In v0.8.2, the safety TSV and JSONL files share one worker. A maximum of 512 queued lines is retained; extra entries are dropped under sustained overload to keep VR responsive. The menu count reflects JSON reports successfully written, not queued records. The 15-second per-subject anti-cheat signal throttle does not change the game's actual reports.
