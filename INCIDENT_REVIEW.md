# Incident Review (v0.8.7)

Automated movement anomalies and observed MonkeAgent.SendReport calls produce **local review candidates**. They are observations, not cheat verdicts. When the wrist menu opens after a new case, it navigates to that case. The HOME menu also offers **Incident Review** to see the review queue.

On the case page select **Type Review Note**, enter up to 140 characters using the wrist keyboard (A-Z, 0-9, Space, Delete, Clear), then press **Done**. Select **Confirm (manual)** or **Dismiss** and answer the separate YES/NO confirmation. Decisions append `facm.manualReview.v1` records to `FACM-Reports.jsonl` using the background writer. These manual decisions are written even if automatic evidence capture is disabled, because the player explicitly chose to record one.

No Gorilla Tag backend report is sent. The recorded decision means only that the local player confirmed or dismissed their own observation. Cases are bounded at 24 and deduplicated by player ID and detector per session. The old movement detector may produce false positives from network and game behavior; always review before confirming.
