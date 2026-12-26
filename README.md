# FACM | FuckAllCheatersMenu

**A client-side Gorilla Tag anti-crash, player-inspection and evidence utility.**

FACM (pronounced *“FACK 'EM”*) helps document suspicious activity and organize evidence for **human review**. Its purpose is to make investigating disruptive players easier, **not** to punish them, run a server-side anti-cheat, or automate official reports.

**Current source version: `v0.8.34`** · BepInEx / Gorilla Tag PCVR · Maintained by **Nexa (TagGodOnYT)**

> [!WARNING]
> **Using mods can put your Gorilla Tag account at risk, even when your intention is to catch cheaters.** FACM has no official approval or ban exemption from Another Axiom. Its detections are observations, not proof. Some earlier builds have been tested in live VR, but the current v0.8.34 source still requires a fresh build and in-game regression test.

## What FACM does

| Area | Current behavior |
| --- | --- |
| **Anti-crash** | Local guards for malformed network events, selected RPC failures and excessive error loops. The malformed-signal flood guard can temporarily quarantine one sender/event-code pair after repeated exceptions. |
| **Player Inspector** | Live player metrics, nearby rig information, observed anti-cheat counts, and a frozen `PLAYER LEFT` snapshot when someone disconnects. |
| **Profile / Report Guns** | Local finger/hand-directed player selection. Profile opens the inspector; Report Gun creates a review draft. **Neither sends a report to Gorilla Tag.** |
| **Nameplates and outlines** | Local player overlays, observed AC information, and optional yellow highlighting of players **reported locally**. |
| **Movement observations** | Samples unusual displacement and sustained horizontal movement with role-sensitive allowances and falling exclusions. Physics, latency and unusual game mechanics can cause false positives. |
| **Mass Tag observations** | Looks for unusual infection changes and proximity patterns. Room-wide anomalies do **not** authoritatively identify the tagger. |
| **Anti-cheat call observation** | Tracks certain `MonkeAgent.SendReport` observations, including QuestScore-related reasons. These are **local calls**, not backend verdicts or a guaranteed mod-menu signature. |
| **Staff-associated cosmetics** | Checks remote rigs for Stick, Admin Badge and Forest Guide/Twig markers. **AA badge alone is excluded.** Shows an anonymous *possible staff* notice only. |
| **Disconnect diagnostics** | Records unknown-cause departures and contextual data. Staff timing is correlated only against a separate, locally supplied verified-ID allowlist; an unexpected departure is **not** proof of cheating. |
| **Incident review and evidence** | QWERTY notes, manual confirmation/dismissal, dated local case folders, JSON/TXT records and OBS Replay Buffer clips. |
| **Recent rooms** | Visited-room history with a guarded quick-join flow that avoids creating a missing room. |

FACM does **not** automatically ban, kick, crash, report, or punish remote players.

### Anti-crash safeguards

The malformed-signal flood mitigation tracks exceptions by actor and Photon event code. After **8 malformed exceptions in 2 seconds**, it may skip that specific event handler for **3 seconds** before reassessing. Other actors and event codes are unaffected by this targeted guard.

This is a local defensive mitigation, **not an exact packet counter or a verified attribution of malicious intent**. It is configurable through `[Protection] QuarantineMalformedSignalFloods` (default `true`, restart to apply). See [detection and anti-crash details](docs/DETECTION.md).

## How reporting works

FACM deliberately separates **detection**, **your own assessment**, and **submission to Gorilla Tag**.

1. **Observe:** A detector or Report Gun can add a local incident-review candidate.
2. **Review:** Inspect the player, review the observation, add notes, and choose **Confirm Detection**, **Report Locally**, or **Dismiss**.
3. **Archive:** Explicitly confirmed or locally reported cases are saved under the game's `Reports/` directory. If OBS Replay Buffer is configured, FACM can request a clip and attach it to the case.
4. **Submit later:** After the gameplay session, the maintainer manually submits suitable cases through **Gorilla Tag's Discord Dyno reporting form**.

**Important status distinctions:**

| Status | Meaning |
| --- | --- |
| `reported_locally` | FACM's local assessment and marker. **Not submitted to GTAG.** |
| `confirmed_by_user` | The user confirmed an observation; it remains a human assessment, not independent proof. |
| `_REPORTED` folder suffix | A **manual archive naming convention** indicating that a report was actually submitted to GTAG via Dyno. FACM does not infer or send this automatically. |
| `clipStatus: saved / capture_failed / not_captured` | Whether local OBS evidence was attached; independent of reporting status. |

Dismissed or automatically observed events are not automatically official reports. A local detector flag, a QuestScore-related call, or a departure near a staff arrival **must not be described as a guaranteed cheating verdict**.

More on storage, decision semantics and OBS: [Reporting documentation](docs/REPORTING.md).

## OBS recording and evidence storage

OBS Studio **28+**, its built-in **obs-websocket v5**, and an already-running **Replay Buffer** are required for automatic case clips.

- Enable the OBS WebSocket server in **Tools → WebSocket Server Settings** (typically port `4455`).
- Configure `[OBS] WebSocketPort`, `ClipOnManualDecision` and the WebSocket password in the FACM BepInEx config, or supply the password through `FACM_OBS_PASSWORD`.
- Use **FACM → Diagnostics → Check OBS Replay** before a session.
- A completed copy is placed in the specific case folder without deleting OBS's original recording. Capture and archive/index updates run off the main rendering thread.

The archive contains `Reports/Index.json` and dated per-case directories containing `Info.json`, `Info.txt` and an optional video. Each case gets its own directory to prevent overwrites.

**OBS capture can fail without losing the case metadata.** The UI should only show **OBS CLIP SAVED** after the archive update succeeds. The OBS integration and anti-crash protections have had live-user testing in earlier versions; the latest source changes still need retesting.

## Streaming and identity privacy

**Player ID shortening in FACM's UI is always enabled**, not just in Streamer Mode. A full 16-character example such as `1C3464ADE74B69E4` appears as `1C******E4` in FACM-generated on-screen text.

Enable **FACM → Settings → Streamer Mode** (or `[Privacy] StreamerMode = true`) to also hide room codes as `[PRIVATE]`.

| Surface | Identity handling |
| --- | --- |
| FACM player inspector, review screens, gun selection, nameplates and notifications | Player IDs are shortened to the first two and last two characters where recognized. |
| Staff cosmetic notice | **“Possible staff joined”** only. No nickname, ID, actor number, room code or matching cosmetic, even with Streamer Mode disabled. **No review/case/clip is opened by this detector.** |
| New report **folder** names | Masked identifier such as `1C______E4` (underscores are Windows-safe). |
| Archived **OBS clip filename** | **Full player ID retained** for private, offline evidence filing. |
| FACM **OBS CLIP SAVED / FAILED** notifications | Generic outcome only, **no filename, player ID or private path**. |
| Private `Info.txt`, `Info.json`, `Index.json` and diagnostic logs | Original identifiers remain available to correlate cases and prepare official reports. |

**Privacy limitation:** FACM only controls its own interface and the names of the files it creates. It **cannot redact pixels in OBS video** or hide identifying information in vanilla Gorilla Tag interfaces, other mods, the desktop, File Explorer, Discord, or OBS's own windows. **Do not show raw case folders, private logs, or evidence filenames on stream.** Clear an older OBS Replay Buffer after enabling privacy features, and inspect the actual OBS preview before going live. This is a risk-reduction feature, not a privacy or ban guarantee.

### Anonymous staff-associated alerts

The optional detector scans available remote rig cosmetics about every **0.8 seconds** for:

- **Mod Stick:** `LBAAK`
- **Administrator Badge:** `LBAAD`
- **Forest Guide / Twig-associated marker:** `LMAPY`

The **Another Axiom (AA) badge is not a match**. Cosmetic data can be incomplete, spoofed, or associated with roles that do not convey current moderation privileges, so the notification is intentionally worded **“Possible staff joined.”**

This detector never adds a case, review candidate, OBS clip, official report, or automatic action. It is separate from the explicitly configured verified-ID allowlist used as *context* for departure diagnostics.

Toggle via **Safety → Staff Cosmetic Alerts** or `[Safety] StaffCosmeticAlerts = true`.

## Build and verification

FACM targets Gorilla Tag PCVR with **BepInEx 5** and the game's managed assemblies. It is **not** a standalone application or a Quest-native APK.

1. Install the compatible BepInEx environment for the PCVR Gorilla Tag build.
2. Open [FuckAllCheatersMenu.csproj](FuckAllCheatersMenu.csproj) in the project directory.
3. Point `GorillaTagManagedDir` and, if needed, `BepInExCoreDir` to your installed Gorilla Tag and BepInEx assemblies.
4. Build with `dotnet build -c Release`, install the resulting plugin DLL in `BepInEx/plugins`, and validate the menu, detections, OBS connection and privacy behavior **in-game**.

Focused source-level regression tests live in [Tests/Program.cs](Tests/Program.cs) and [Tests/ArcadeGuardTests.csproj](Tests/ArcadeGuardTests.csproj). They do not replace runtime VR testing. No compatibility or zero-false-positive guarantee is implied.

## Documentation and source

| Topic | Documentation / implementation |
| --- | --- |
| Full documentation index | [docs/INDEX.md](docs/INDEX.md) |
| Roadmap and rollback checkpoints | [docs/ROADMAP.md](docs/ROADMAP.md) |
| Heuristics, false-positive limits and anti-crash guards | [docs/DETECTION.md](docs/DETECTION.md) |
| Reporting, reviews, OBS setup and evidence files | [docs/REPORTING.md](docs/REPORTING.md) |
| Wrist menu, player targeting and keyboard | [docs/VR_UI.md](docs/VR_UI.md) |
| Recent-room history and quick join | [docs/ROOMS.md](docs/ROOMS.md) |
| Bootstrap and module registration | [Plugin.cs](Plugin.cs), [Core/ModuleManager.cs](Core/ModuleManager.cs) |
| Wrist menu and player tools | [WristMenu.cs](WristMenu.cs), [Core/PlayerTargeting.cs](Core/PlayerTargeting.cs) |
| Streamer privacy and staff cosmetics | [Core/StreamerPrivacy.cs](Core/StreamerPrivacy.cs), [Modules/StaffCosmeticObserver.cs](Modules/StaffCosmeticObserver.cs) |
| Archiving, OBS capture and anti-crash | [Core/ReportArchive.cs](Core/ReportArchive.cs), [Core/ObsReplayCapture.cs](Core/ObsReplayCapture.cs), [Modules/AntiCrash.cs](Modules/AntiCrash.cs) |

## Development transparency

**FACM is an AI-assisted project directed and maintained by Nexa (TagGodOnYT).** The maintainer makes the architectural, technical and moderation-workflow decisions. AI tools, including ChatGPT, are used to accelerate code drafting, debugging, research and documentation. This is a development workflow choice, **not a claim that the maintainer lacks independent programming ability**.

AI assistance does not establish correctness, safety, live game compatibility, or authorized use. Source changes require review, builds and runtime verification.

See [third-party notices](THIRD_PARTY_NOTICES.md) and [reference code attribution](Reference%20Code/README.md).
