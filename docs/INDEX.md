# FACM documentation index

**Start here:** [Repository README](../README.md) · [Roadmap with exact rollback commits](ROADMAP.md)

FACM is a local defensive/inspection utility for Gorilla Tag. Its incident cases are **manual review records**, not official game reports, server-confirmed anti-cheat determinations or remote punishments.

## Choose the task, then go to the source

| Task / question | Documentation | Actual implementation |
| --- | --- | --- |
| What are we building next? | [ROADMAP](ROADMAP.md) | [Module registration](../Core/ModuleManager.cs), [Wrist menu](../WristMenu.cs) |
| Why is a player flagged for movement? | [DETECTION: movement](DETECTION.md#current-movement-heuristic-v0821v0822) | [MovementSpeedPolicy](../Modules/MovementSpeedPolicy.cs), [SafetyEvidence](../Modules/SafetyEvidence.cs) |
| How does FACM observe game anti-cheat calls? | [DETECTION: AC observer](DETECTION.md#locally-observed-games-anti-cheat-calls-v0818) | [AntiCheatMonitor](../Modules/AntiCheatMonitor.cs) |
| How are anti-crash / RPC guards implemented? | [DETECTION: current source map](DETECTION.md#current-source-map) | [AntiCrash](../Modules/AntiCrash.cs), [AntiCrashAdditional](../Modules/AntiCrashAdditional.cs), [AntiCrashArcadeRpc](../Modules/AntiCrashArcadeRpc.cs) |
| How does proximity-aware Mass Tag anomaly detection work? | [DETECTION: Mass Tag prototype](DETECTION.md#mass-tagging-proximity-aware-room-anomaly-prototype-v0828-development) | [MassTagObserver](../Modules/MassTagObserver.cs), [MassTagProximityPolicy](../Modules/MassTagProximityPolicy.cs), [SafetyEvidence](../Modules/SafetyEvidence.cs) |
| How do I review, dismiss, or report locally? | [REPORTING: current workflow](REPORTING.md#current-case-workflow) | [IncidentReviewQueue](../Core/IncidentReviewQueue.cs), [WristMenu](../WristMenu.cs) |
| How are notes and evidence saved? | [REPORTING: evidence formats](REPORTING.md#evidence-formats-and-privacy) | [IncidentFileWriter](../Core/IncidentFileWriter.cs), [LocalIncidentReports](../Core/LocalIncidentReports.cs) |
| Why isn't a confirmed case marked yellow? | [REPORTING: UX issue](REPORTING.md#current-case-workflow) | [IncidentReviewQueue](../Core/IncidentReviewQueue.cs), [LocalUserReports](../Core/LocalUserReports.cs) |
| Where is the VR keyboard and what will replace it? | [VR UI: keyboard](VR_UI.md#review-note-keyboard) | [WristMenu](../WristMenu.cs) (`OpenReviewKeyboard`) |
| How do Profile/Report Guns aim and lock to players? | [VR UI: beam evolution](VR_UI.md#beam-evolution-historical-vs-current-behavior) | [PlayerTargeting](../Core/PlayerTargeting.cs) |
| Where do I change wrist position or scale behavior? | [VR UI: anchoring and scale](VR_UI.md#current-wrist-anchoring-v0823v0825) | [WristMenu](../WristMenu.cs) |
| Why does native SteamVR input have a toggle? | [VR UI: input performance](VR_UI.md#input-performance--steamvr-investigation-v085) | [MenuOpenInput](../Core/MenuOpenInput.cs), [LocalMenuSettings](../Modules/LocalMenuSettings.cs) |
| How does recent-room history work? | [ROOMS](ROOMS.md) | [RecentRooms](../Core/RecentRooms.cs) |
| Where are basic focused guard tests? | [DETECTION: testing](DETECTION.md#test-requirements) | [Tests/Program](../Tests/Program.cs), [Tests/ArcadeGuardTests.csproj](../Tests/ArcadeGuardTests.csproj) |
| Where do I find upstream template attribution? | [THIRD_PARTY_NOTICES](../THIRD_PARTY_NOTICES.md) | [Reference Code/README](../Reference%20Code/README.md) |

## Document ownership

- [ROADMAP.md](ROADMAP.md): the **canonical full goal backlog** and original individual source-control rollback checkpoints. Older rows are preserved as development history.
- [DETECTION.md](DETECTION.md): what detectors currently try, what is unverified, and future research. **Do not mistake observation windows for validated thresholds**.
- [REPORTING.md](REPORTING.md): manual decisions, data integrity, saved files, user ID marks, planned history recovery.
- [VR_UI.md](VR_UI.md): latest wrist geometry, stable aiming, input fixes and the planned QWERTY editor. Explains where older designs were superseded.
- [ROOMS.md](ROOMS.md): recent-room history and safe quick join.

## Documentation housekeeping

The original stand-alone version notes from the repository root were consolidated into these topic documents to remove duplicated/stale descriptions. The historical contents remain available via Git commit history. Runtime facts must still be tested on the user's installed Gorilla Tag assemblies; repository commits are **source checkpoints**, not proof that a plugin loaded successfully in VR.

When a new feature ships, update the relevant topic document and the roadmap. Avoid adding another one-off root `.md` file for each minor change.
