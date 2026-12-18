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

## v0.8.3 VR performance adjustments

- The RPC/Photon hang watchdog is diagnostic-only and **disabled by default**. To enable full tracing for troubleshooting, set `[Diagnostics] EnableHangWatchdog = true` in the generated BepInEx plugin config, then restart the game. Ordinary anti-crash protections remain active.
- Nameplate line-of-sight raycasts are cached for approximately 100 to 150 ms per player and staggered across players, instead of two raycasts per player per render frame. This can introduce a short visibility lag behind walls, in exchange for less main-thread physics work.
- The anti-crash rejection summary log is throttled to once every six seconds rather than every two seconds; it still records safety events through the existing evidence pathway.

## v0.8.4 stutter isolation (temporary diagnostic default)

The **Safety > Save Local Evidence** switch now controls both TSV and JSONL output and the new anti-cheat metadata signal. It is **off by default** for a clean A/B comparison with the v0.8.0 behavior. Turning it on enables all file recording again; the setting persists in `[Evidence] SaveLocalEvidence` in the BepInEx plugin config. All defensive network guards, VR safety alerts, movement observation, and existing player inspector functionality remain enabled with logging off. The file writer thread also sleeps when its queue is empty instead of waking every 200 ms. If freezing persists with recording off, test the unmodified v0.8.0 DLL to distinguish other changes; this does not prove the exact cause without in-game frame profiling.
