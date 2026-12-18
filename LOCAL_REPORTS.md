# FACM local metadata reports (v0.8.1)

Structured incidents are written to Gorilla Tag/BepInEx/FACM-Reports.jsonl.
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
