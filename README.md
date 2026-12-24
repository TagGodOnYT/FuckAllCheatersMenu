# FACM (FuckAllCheatersMenu)

A **Gorilla Tag player-inspection, anti-crash and local evidence tool**. FACM is intended to help identify and document suspicious behavior, not grant gameplay advantages or punish players.

> **Important:** All flags are local observations for review. **Report Locally** writes a local decision and mark; it does **not** send an official Gorilla Tag report. Development checkpoints may be source-only and require in-game verification.

**OBS replay clips (v0.8.29 source):** FACM can request OBS Studio's existing
Replay Buffer on **Report Locally** and **Confirm Detection**, then copy the
completed video into the matching `Reports/` case folder and update the
JSON index. Enable OBS's WebSocket server and Replay Buffer first, configure
the local OBS password in `[OBS]` or `FACM_OBS_PASSWORD`, and use
**Diagnostics > Check OBS Replay** to verify the connection. Full instructions
and caveats: [Reporting and OBS setup](docs/REPORTING.md#obs-replay-setup).
This path still needs a real OBS + Gorilla Tag runtime test.

## Streamer Mode (v0.8.31, source pending build/VR verification)

Turn on **FACM > Settings > Streamer Mode** before starting OBS Replay
Buffer or a live stream. The persistent setting is also
`[Privacy] StreamerMode = true` in
`BepInEx/config/com.nexa.fuckallcheatersmenu.cfg`.

Streamer Mode masks persistent player IDs as `[HIDDEN]` and room codes as
`[PRIVATE]` in FACM's visible Player Inspector, live review/details, Profile
Gun status, recent-room list, quick-join status, nameplates and VR safety
notifications. It also filters ID-shaped strings in text such as review
notes, and scrubs already-visible FACM panels when enabled. The mode never
changes actual network IDs or the private `Reports/` case data, OBS case
files, saved report index, or anti-cheat attribution.

**Scope:** This only hides FACM-generated screen text. It does **not**
redact the vanilla Gorilla Tag room computer/UI, other mods, Discord,
Windows Explorer, OBS's own controls, live chat, game audio or BepInEx
console/log files. Avoid capturing those windows or manually showing your
private evidence folders on stream. If a player ID was visible before
enabling the toggle, any footage already held in OBS Replay Buffer may
still contain it; clear/restart the buffer before recording or streaming.

The masking logic does not guarantee that arbitrary IDs in unusual formats
or strings embedded in third-party interfaces are hidden. Verify your OBS
preview before going live; never treat a privacy toggle as ban immunity.

## Anonymous staff-associated cosmetic notices (v0.8.32, source pending VR QA)

FACM can scan remote Gorilla Tag rig cosmetics approximately every 0.8 seconds
for the Mod Stick (`LBAAK`), Administrator Badge (`LBAAD`) and the
Forest Guide/Twig-associated marker (`LMAPY`). The Another Axiom (AA)
badge alone **does not** trigger any notification. Cosmetic data is a
client-visible observation, not verified staff privileges; cosmetic spoofing
or historic guide entitlements can cause false positives.

The only alert is **"Possible staff joined"**, with the neutral text
**"Staff-associated cosmetic observed (unverified)."** It NEVER contains
a nickname, persistent user ID, actor number, room code, or even the
specific matching cosmetic. This applies whether Streamer Mode is enabled
or disabled. Internally, actor numbers are transient deduplication keys
only. The observer makes **no report case, incident review, OBS capture,
official report, kick, or room leave**. Existing detection systems continue
to operate independently. Notifications are emitted once per observed
player per room, not every frame. This notice can also appear when joining
a room where such a cosmetic was already present.

Toggle `FACM > Safety > Staff Cosmetic Alerts`, or configure
`[Safety] StaffCosmeticAlerts = true`.

## Development transparency

**FACM is an AI-assisted development project.** It is directed and maintained by **Nexa (TagGodOnYT)**, a developer who is capable of designing and implementing these systems independently. AI tools, including ChatGPT, are used primarily to **save time and accelerate development**, including code drafting and refinement, research, debugging, and documentation. Using AI is a workflow choice, **not an indication of a lack of programming skill or technical understanding**.

The maintainer determines the project's goals, architecture, and final development decisions. AI assistance does **not** guarantee that code is correct, secure, compatible with the current game build, or tested in VR. All source changes and detection claims still require review and real-world validation.

## Quick access

| What you need | Open |
| --- | --- |
| **📚 Complete documentation index** | [docs/INDEX.md](docs/INDEX.md) |
| **🎯 Current goals and rollback checkpoints** | [docs/ROADMAP.md](docs/ROADMAP.md) |
| **🛡️ Anti-cheat logic, Tag All and Ghost Mode research** | [docs/DETECTION.md](docs/DETECTION.md) |
| **📋 Cases, recovery plans, notes and local evidence** | [docs/REPORTING.md](docs/REPORTING.md) |
| **⌨️ Wrist menu, QWERTY plan, Profile/Report Gun targeting** | [docs/VR_UI.md](docs/VR_UI.md) |
| **🗺️ Recent rooms and quick join** | [docs/ROOMS.md](docs/ROOMS.md) |

## Jump straight into the code

| Component | Implementation |
| --- | --- |
| Entrypoint / plugin bootstrap | [Plugin.cs](Plugin.cs) |
| Wrist UI, case review & keyboard | [WristMenu.cs](WristMenu.cs) |
| Profile Gun / Report Gun targeting | [Core/PlayerTargeting.cs](Core/PlayerTargeting.cs) |
| Movement detection and evidence | [Modules/MovementSpeedPolicy.cs](Modules/MovementSpeedPolicy.cs) · [Modules/SafetyEvidence.cs](Modules/SafetyEvidence.cs) |
| Local anti-cheat report observer | [Modules/AntiCheatMonitor.cs](Modules/AntiCheatMonitor.cs) |
| Defensive networking | [Modules/AntiCrash.cs](Modules/AntiCrash.cs) · [Modules/AntiCrashAdditional.cs](Modules/AntiCrashAdditional.cs) |
| Cases, saved local decisions and file writer | [Core/IncidentReviewQueue.cs](Core/IncidentReviewQueue.cs) · [Core/IncidentFileWriter.cs](Core/IncidentFileWriter.cs) |
| Local reported-user markers | [Core/LocalUserReports.cs](Core/LocalUserReports.cs) |
| Recent rooms | [Core/RecentRooms.cs](Core/RecentRooms.cs) |
| Tests | [Tests/Program.cs](Tests/Program.cs) |

**Working on a specific subsystem?** The [docs index](docs/INDEX.md) links each behavior to its relevant documentation **and C# implementation**.

## Building and testing

The code targets the actual installed Gorilla Tag/BepInEx dependencies configured in [FuckAllCheatersMenu.csproj](FuckAllCheatersMenu.csproj). Build locally on the Windows machine with the proper game assemblies and verify in Oculus PC / SteamVR rather than assuming source commits mean runtime success.

See [third-party attribution](THIRD_PARTY_NOTICES.md) and [Reference Code notes](Reference%20Code/README.md).
