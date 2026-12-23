using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using BepInEx.Configuration;
using Photon.Pun;
using UnityEngine;
using FuckAllCheatersMenu.Modules;

namespace FuckAllCheatersMenu
{
    // Client-side observations, not server-side verdicts or proof of a cheat.
    // User IDs and reasons are stored locally; never sent to other players.
    internal sealed class SafetyEvidence : ILocalModule, IDisposable
    {
        // Sample each rendered VR frame when possible, even if a teleport
        // lasts only 1-2 frames. Sustained-speed threshold remains 0.15s.
        private const float SampleInterval = 0.005f;
        private const float RequiredMovementDuration = 0.15f;
        private const float TransientMinimumMeters = 2.0f;
        private const float TransientMinimumMetersPerSecond = 70f;
        private readonly ConcurrentQueue<Observation> _pending = new();
        private readonly Dictionary<string, MotionSample> _motion = new();
        private readonly Dictionary<string, float> _lastEvent = new();
        private readonly HashSet<string> _seen = new();
        private readonly List<string> _expired = new();
        private readonly VrSafetyNotifications _hud;
        private readonly Action<string> _log;
        private readonly IncidentFileWriter _writer;
        private readonly LocalIncidentReports _reports;
        private readonly ConfigEntry<bool> _saveEvidence;
        private readonly IncidentReviewQueue _reviews;
        internal IncidentReviewQueue Reviews => _reviews;
        private object? _room;
        private volatile string _roomCodeSnapshot = "";
        private float _nextMotionSample;
        private bool _visualAlerts = true;
        private bool _movementChecks = true;

        private readonly struct Observation
        {
            internal readonly string Type;
            internal readonly string UserId;
            internal readonly string Player;
            internal readonly string Reason;
            internal readonly float Cooldown;
            internal readonly float? PeakHeadSpeed;
            internal readonly float? HorizontalThreshold;
            internal readonly string MovementClass;
            internal readonly string RoomCode;

            internal Observation(string type, string userId, string player, string reason, float cooldown,
                float? peakHeadSpeed = null, string roomCode = "",
                float? horizontalThreshold = null, string movementClass = "")
            {
                PeakHeadSpeed = peakHeadSpeed;
                RoomCode = roomCode;
                HorizontalThreshold = horizontalThreshold;
                MovementClass = movementClass;
                Type = type;
                UserId = userId;
                Player = player;
                Reason = reason;
                Cooldown = cooldown;
            }
        }

        private sealed class MotionSample
        {
            internal Vector3 Position;
            internal float Time;
            internal float OverspeedStartedAt = -1f;
            internal float Highest;
            internal float LastAlert;
            internal string Role = "";
        }

        public SafetyEvidence(VrSafetyNotifications hud, Action<string> log, string path,
            string reportPath, string archiveRoot, ConfigEntry<bool> saveEvidence)
        {
            _hud = hud;
            _log = log;
            _saveEvidence = saveEvidence;
            _writer = new IncidentFileWriter(path, reportPath, archiveRoot);
            _reviews = new IncidentReviewQueue(_writer);
            _reports = new LocalIncidentReports(_writer)
            {
                Enabled = saveEvidence.Value
            };
        }

        public void Register(ModuleManager manager)
        {
            manager.Register("Safety", new MenuEntry("VR Safety Alerts", () =>
            {
                _visualAlerts = !_visualAlerts;
                manager.Status = _visualAlerts ? "Safety alerts visible" : "Safety alerts hidden";
            }, () => _visualAlerts));

            manager.Register("Safety", new MenuEntry("Movement Evidence", () =>
            {
                _movementChecks = !_movementChecks;
                _motion.Clear();
                manager.Status = _movementChecks ? "Passive movement checks enabled" : "Movement checks disabled";
            }, () => _movementChecks));

            manager.Register("Safety", new MenuEntry("Save Local Evidence", () =>
            {
                _saveEvidence.Value = !_saveEvidence.Value;
                _reports.Enabled = _saveEvidence.Value;
                manager.Status = _saveEvidence.Value
                    ? "Local TSV + JSON reports ON" : "Local incident file logging OFF";
            }, () => _saveEvidence.Value));

            manager.Register("Diagnostics", new MenuEntry("Report File Status", () =>
            {
                manager.Status = (_saveEvidence.Value ? "Logging ON | " : "Logging OFF | ") +
                    _reports.WrittenCount + " JSON reports written";
            }));
        }

        public void AntiCheatSignal(string userId, string player, string reason,
            int count, int totalCount, bool reasonSpecificCount)
        {
            if (_pending.Count >= 256 || string.IsNullOrEmpty(userId) || count <= 1)
            {
                return;
            }

            // QuestScore has its own report count; all other reasons use the
            // overall per-player count. Neither measures underlying RPCs.
            string detail = reasonSpecificCount
                ? "QuestScore reports: " + count.ToString(CultureInfo.InvariantCulture) +
                    " | Total AC reports: " + totalCount.ToString(CultureInfo.InvariantCulture) +
                    " | " + Safe(reason, 90)
                : "Total AC reports: " + totalCount.ToString(CultureInfo.InvariantCulture) +
                    " | " + Safe(reason, 90);
            _pending.Enqueue(new Observation("ANTICHEAT_SIGNAL", userId, player,
                detail, 30f, null, _roomCodeSnapshot));
        }

        public void NetworkGuard(string reason, string? userId)
        {
            // This callback may run inside a Harmony prefix/finalizer. No IO
            // or Unity object manipulation belongs on the guarded call stack.
            if (_pending.Count >= 256)
            {
                return;
            }

            _pending.Enqueue(new Observation("NETWORK_GUARD",
                userId ?? string.Empty, string.Empty, reason, 20f, null, _roomCodeSnapshot));
        }

        private void FlagMovement(string id, string name, float speed,
            float threshold, string role, bool transient = false)
        {
            if (_pending.Count >= 256)
            {
                return;
            }

            string reason = transient
                ? "Brief remote rig displacement " +
                    speed.ToString("F1", CultureInfo.InvariantCulture) +
                    " m/s (" + role + "; single-sample teleport candidate; unverified)"
                : "Sustained horizontal head speed " +
                    speed.ToString("F1", CultureInfo.InvariantCulture) + " m/s exceeds " +
                    threshold.ToString("F1", CultureInfo.InvariantCulture) +
                    " m/s " + role +
                    " allowance (0.15s observation; falling excluded; unverified)";
            _pending.Enqueue(new Observation("MOVEMENT_ANOMALY", id, name,
                reason, 60f, speed, _roomCodeSnapshot, threshold, role));
        }

        // A room anomaly is evidence of an unexplained infection-state
        // transition, NOT attribution to any player. No official report is sent.
        internal void RoomMassTagAnomaly(MassTagEvidence incident)
        {
            if (_visualAlerts)
            {
                _hud.Show("Possible mass tagging",
                    incident.SpatiallyUnexplainedCount.ToString(CultureInfo.InvariantCulture) +
                    " distant infections | Room " + Safe(incident.RoomCode, 24) +
                    " | UNVERIFIED", false);
            }

            // Respect the global recording switch. This remains a passive
            // observation even when the user has file logging disabled.
            if (!_saveEvidence.Value)
            {
                return;
            }

            try
            {
                string id = Guid.NewGuid().ToString("N");
                var json = new System.Text.StringBuilder(2048);
                json.Append("{\"schema\":\"facm.roomAnomaly.v1\"");
                AppendMassTagString(json, "incidentId", id);
                AppendMassTagString(json, "timestampUtc",
                    incident.ObservedUtc.ToString("O", CultureInfo.InvariantCulture));
                AppendMassTagString(json, "kind", "ROOM_MASS_TAG_ANOMALY");
                AppendMassTagString(json, "roomCode", Safe(incident.RoomCode, 48));
                AppendMassTagString(json, "attribution", "room_wide_unknown");
                AppendMassTagString(json, "confidence", "unverified");
                AppendMassTagString(json, "masterUserId", Safe(incident.MasterUserId, 96));
                json.Append(",\"masterActorNumber\":");
                json.Append(incident.MasterActorNumber.ToString(CultureInfo.InvariantCulture));
                json.Append(",\"previousInfectedCount\":");
                json.Append(incident.PreviousInfectedCount.ToString(CultureInfo.InvariantCulture));
                json.Append(",\"newlyInfectedCount\":");
                json.Append(incident.NewlyInfectedCount.ToString(CultureInfo.InvariantCulture));
                json.Append(",\"spatiallyUnexplainedCount\":");
                json.Append(incident.SpatiallyUnexplainedCount.ToString(CultureInfo.InvariantCulture));
                json.Append(",\"sampleWindowSeconds\":");
                json.Append(incident.SampleWindowSeconds.ToString("0.###", CultureInfo.InvariantCulture));
                json.Append(",\"proximityAllowanceMeters\":");
                json.Append(incident.ContactAllowanceMeters.ToString("0.###", CultureInfo.InvariantCulture));
                AppendMassTagString(json, "limitations",
                    "Observer-only infection sets and sampled poses; no known tagger or validated game report. " +
                    "Network delay, position interpolation, round transitions and game mechanics may explain this.");
                json.Append(",\"participants\":[");

                for (int i = 0; i < incident.Players.Count; i++)
                {
                    MassTagPlayer player = incident.Players[i];
                    if (i > 0)
                    {
                        json.Append(',');
                    }

                    json.Append("{\"userId\":");
                    LocalIncidentReports.Quote(json, Safe(player.UserId, 96));
                    AppendMassTagString(json, "name", Safe(player.PlayerName, 40));
                    json.Append(",\"actorNumber\":");
                    json.Append(player.ActorNumber.ToString(CultureInfo.InvariantCulture));
                    json.Append(",\"infected\":");
                    json.Append(player.Infected ? "true" : "false");
                    json.Append(",\"newlyInfected\":");
                    json.Append(player.NewlyInfected ? "true" : "false");
                    json.Append(",\"spatiallyUnexplained\":");
                    json.Append(player.SpatiallyUnexplained ? "true" : "false");
                    json.Append(",\"observedPosition\":");
                    AppendMassTagPosition(json, player.HasPosition, player.Position);
                    json.Append(",\"previousObservedPosition\":");
                    AppendMassTagPosition(json, player.HasPreviousPosition,
                        player.PreviousPosition);
                    json.Append('}');
                }

                json.Append("],\"sentToGameBackend\":false}");
                _writer.EnqueueJson(json.ToString() + "\n");

                var readable = new System.Text.StringBuilder(1200);
                readable.AppendLine("============================================================");
                readable.AppendLine("[ROOM ANOMALY] POSSIBLE MASS TAGGING | UNVERIFIED");
                readable.AppendLine("Incident ID  : " + id);
                readable.AppendLine("Time (UTC)   : " +
                    incident.ObservedUtc.ToString("O", CultureInfo.InvariantCulture));
                readable.AppendLine("Room code    : " + Safe(incident.RoomCode, 48));
                readable.AppendLine("Prior infected: " + incident.PreviousInfectedCount);
                readable.AppendLine("New infections: " + incident.NewlyInfectedCount);
                readable.AppendLine("Distant cases : " + incident.SpatiallyUnexplainedCount);
                readable.AppendLine("Master actor  : " + incident.MasterActorNumber +
                    " (context only; NOT a suspect)");
                readable.AppendLine("Participants  :");
                foreach (MassTagPlayer player in incident.Players)
                {
                    readable.Append("  ");
                    readable.Append(LocalIncidentReports.Human(player.PlayerName, 40));
                    readable.Append(" | ");
                    readable.Append(LocalIncidentReports.Human(player.UserId, 96));
                    readable.Append(" | actor ");
                    readable.Append(player.ActorNumber);
                    readable.Append(" | ");
                    readable.AppendLine(player.SpatiallyUnexplained ? "DISTANT NEW INFECTION" :
                        player.NewlyInfected ? "new infection" :
                        player.Infected ? "already infected" : "not infected");
                }

                readable.AppendLine("Suspected user: UNKNOWN; room-wide observation only");
                readable.AppendLine("Limitations  : Unverified sampled rig positions; not a tagger ID.");
                readable.AppendLine("Game report  : NOT SENT");
                readable.AppendLine("============================================================");
                readable.AppendLine();
                _writer.EnqueueReadable(readable.ToString());

                string tsv = incident.ObservedUtc.ToString("O", CultureInfo.InvariantCulture) +
                    "\tROOM_MASS_TAG_ANOMALY\t\t\t" +
                    "Unexplained new infections: " +
                    incident.SpatiallyUnexplainedCount.ToString(CultureInfo.InvariantCulture) +
                    "\t" + Safe(incident.RoomCode, 48) + "\n";
                _writer.EnqueueTsv(tsv);
            }
            catch (Exception error)
            {
                _log("FACM room anomaly evidence unavailable: " + error.Message);
            }
        }


        // A Photon leave callback is an outcome, not a verified cause.
        // Never label a player as having crashed, shut down, or cheated.
        internal void RemotePlayerDeparted(RemoteDepartureEvidence departure)
        {
            // Only responsive, far-from-known-exit departures arrive here.
            // Preserve a manual review path without asserting cheating.
            bool coverageKnown = departure.HasLocationCoverage;
            bool activityKnown = departure.WasResponsiveAtDeparture;
            string kind = !coverageKnown || !activityKnown
                ? "UNCLASSIFIED_DEPARTURE"
                : departure.StaffJoinedSecondsAgo.HasValue
                    ? "POSSIBLE_ANTI_STAFF_EXIT" : "POSSIBLE_MOD_MENU_EXIT";
            string details = "Responsive departure; " +
                "exit " + (departure.ExitTriggerCount > 0
                    ? departure.NearestExitMeters.ToString("F1", CultureInfo.InvariantCulture) + "m"
                    : "unknown") +
                "; computer " + (departure.ComputerCount > 0
                    ? departure.NearestComputerMeters.ToString("F1", CultureInfo.InvariantCulture) + "m"
                    : "unknown") +
                "; " + (!coverageKnown ? "map exit coverage incomplete; " : "") +
                (!activityKnown ? "network/pose activity uncertain; " : "") +
                "cause unverified" +
                (departure.StaffJoinedSecondsAgo.HasValue
                    ? "; verified staff arrived " +
                      departure.StaffJoinedSecondsAgo.Value.ToString("F1", CultureInfo.InvariantCulture) +
                      "s earlier" : "");

            if (_reviews.Offer(kind, departure.UserId, departure.PlayerName,
                details, null, departure.RoomCode) && _visualAlerts)
            {
                _hud.Show(!coverageKnown || !activityKnown ? "Departure context unknown"
                        : departure.StaffJoinedSecondsAgo.HasValue
                            ? "Possible anti-staff departure" : "Possible unusual exit",
                    Safe(departure.PlayerName, 20) + " | REVIEW NEEDED, not verified", false);
            }

            if (!_saveEvidence.Value)
            {
                return;
            }

            try
            {
                string incidentId = Guid.NewGuid().ToString("N");
                var json = new System.Text.StringBuilder(720);
                json.Append("{\"schema\":\"facm.playerDeparture.v1\"");
                AppendMassTagString(json, "incidentId", incidentId);
                AppendMassTagString(json, "timestampUtc",
                    departure.ObservedUtc.ToString("O", CultureInfo.InvariantCulture));
                AppendMassTagString(json, "kind", kind);
                AppendMassTagString(json, "userId", Safe(departure.UserId, 96));
                AppendMassTagString(json, "playerName", Safe(departure.PlayerName, 40));
                AppendMassTagString(json, "roomCode", Safe(departure.RoomCode, 48));
                AppendMassTagString(json, "classification", departure.Classification);
                json.Append(",\"locationCoverageVerified\":");
                json.Append(departure.HasLocationCoverage ? "true" : "false");
                json.Append(",\"nearKnownExit\":");
                json.Append(departure.NearExit ? "true" : "false");
                json.Append(",\"nearKnownComputer\":");
                json.Append(departure.NearComputer ? "true" : "false");
                AppendMassTagString(json, "cause", "unknown");
                AppendMassTagString(json, "verifiedStaffUserId",
                    Safe(departure.VerifiedStaffUserId, 96));
                AppendMassTagString(json, "responsivenessSource",
                    departure.ResponsivenessSource);
                AppendMassTagString(json, "limitations",
                    "Observed serialized state updates continued until shortly before " +
                    "the Photon leave callback. This cannot distinguish normal Leave Room " +
                    "from a mod-triggered exit, or determine the reason for departure.");
                json.Append(",\"actorNumber\":");
                json.Append(departure.ActorNumber.ToString(CultureInfo.InvariantCulture));
                json.Append(",\"becameInactive\":");
                json.Append(departure.BecameInactive ? "true" : "false");
                json.Append(",\"rpcEventsObserved\":");
                json.Append(departure.RpcEventsObserved.ToString(CultureInfo.InvariantCulture));
                json.Append(",\"stateEventsObserved\":");
                json.Append(departure.StateEventsObserved.ToString(CultureInfo.InvariantCulture));
                json.Append(",\"recentStateStreak\":");
                json.Append(departure.RecentStateStreak.ToString(CultureInfo.InvariantCulture));
                json.Append(",\"wasResponsiveAtDeparture\":");
                json.Append(departure.WasResponsiveAtDeparture ? "true" : "false");
                json.Append(",\"lastKnownPosition\":[");
                json.Append(departure.LastPosition.x.ToString("0.###", CultureInfo.InvariantCulture));
                json.Append(',');
                json.Append(departure.LastPosition.y.ToString("0.###", CultureInfo.InvariantCulture));
                json.Append(',');
                json.Append(departure.LastPosition.z.ToString("0.###", CultureInfo.InvariantCulture));
                json.Append(']');
                json.Append(",\"exitTriggerCount\":");
                json.Append(departure.ExitTriggerCount.ToString(CultureInfo.InvariantCulture));
                json.Append(",\"computerCount\":");
                json.Append(departure.ComputerCount.ToString(CultureInfo.InvariantCulture));
                AppendNullableDepartureSeconds(json, "lastPositionAgeSeconds",
                    departure.PositionAgeSeconds);
                AppendNullableDepartureSeconds(json, "distanceToExitMeters",
                    departure.NearestExitMeters);
                AppendNullableDepartureSeconds(json, "distanceToComputerMeters",
                    departure.NearestComputerMeters);
                AppendNullableDepartureSeconds(json, "verifiedStaffJoinSecondsBeforeDeparture",
                    departure.StaffJoinedSecondsAgo);
                AppendNullableDepartureSeconds(json, "secondsSinceLastState",
                    departure.SecondsSinceLastState);
                AppendNullableDepartureSeconds(json, "secondsSinceLastRpc",
                    departure.SecondsSinceLastRpc);
                json.Append(",\"officialGameReportSent\":false}");
                _writer.EnqueueJson(json.ToString() + "\n");

                var readable = new System.Text.StringBuilder(590);
                readable.AppendLine("============================================================");
                readable.AppendLine("[UNVERIFIED] " + kind + " | CAUSE UNKNOWN");
                readable.AppendLine("Incident ID  : " + incidentId);
                readable.AppendLine("Time (UTC)   : " +
                    departure.ObservedUtc.ToString("O", CultureInfo.InvariantCulture));
                readable.AppendLine("Player       : " +
                    LocalIncidentReports.Human(departure.PlayerName, 40));
                readable.AppendLine("User ID      : " +
                    LocalIncidentReports.Human(departure.UserId, 96));
                readable.AppendLine("Room code    : " +
                    LocalIncidentReports.Human(departure.RoomCode, 48));
                readable.AppendLine("Actor        : " + departure.ActorNumber);
                readable.AppendLine("Inactive     : " + departure.BecameInactive);
                readable.AppendLine("RPC events   : " + departure.RpcEventsObserved);
                readable.AppendLine("State events : " + departure.StateEventsObserved);
                readable.AppendLine("Last RPC age : " +
                    FormatDepartureSeconds(departure.SecondsSinceLastRpc));
                readable.AppendLine("Last state age: " +
                    FormatDepartureSeconds(departure.SecondsSinceLastState));
                readable.AppendLine("Classification: " + departure.Classification);
                readable.AppendLine("Cause        : UNKNOWN (normal exit vs mod-triggered exit)");
                readable.AppendLine("Observed activity: " + departure.ResponsivenessSource);
                readable.AppendLine("State stream : recent activity observed (not crash proof)");
                readable.AppendLine("Last pose age: " +
                    FormatDepartureSeconds(departure.PositionAgeSeconds));
                readable.AppendLine("Exit distance: " +
                    FormatDepartureSeconds(departure.NearestExitMeters).Replace(" s", " m"));
                readable.AppendLine("PC distance  : " +
                    FormatDepartureSeconds(departure.NearestComputerMeters).Replace(" s", " m"));
                readable.AppendLine("Known exits : " + departure.ExitTriggerCount +
                    " | known computers: " + departure.ComputerCount);
                readable.AppendLine("Near exit/PC: " + departure.NearExit +
                    " / " + departure.NearComputer);
                readable.AppendLine("Verified staff joined: " +
                    (departure.StaffJoinedSecondsAgo.HasValue
                        ? FormatDepartureSeconds(departure.StaffJoinedSecondsAgo) +
                          " earlier | " + Safe(departure.VerifiedStaffUserId, 96)
                        : "no verified arrival observed"));
                readable.AppendLine("Game report  : NOT SENT");
                readable.AppendLine("============================================================");
                readable.AppendLine();
                _writer.EnqueueReadable(readable.ToString());

                string tsv = departure.ObservedUtc.ToString("O", CultureInfo.InvariantCulture) +
                    "\t" + kind + "\t" + Safe(departure.UserId, 96) +
                    "\t" + LocalIncidentReports.Human(departure.PlayerName, 40) +
                    "\t" + departure.Classification + " | cause unknown\t" +
                    Safe(departure.RoomCode, 48) + "\n";
                _writer.EnqueueTsv(tsv);
            }
            catch (Exception error)
            {
                _log("FACM departure evidence unavailable: " + error.Message);
            }
        }

        private static string FormatDepartureSeconds(float? seconds)
        {
            return seconds.HasValue
                ? seconds.Value.ToString("0.###", CultureInfo.InvariantCulture) + " s"
                : "not observed";
        }

        private static void AppendNullableDepartureSeconds(
            System.Text.StringBuilder json, string key, float? seconds)
        {
            json.Append(",\"");
            json.Append(key);
            json.Append("\":");
            json.Append(seconds.HasValue
                ? seconds.Value.ToString("0.###", CultureInfo.InvariantCulture)
                : "null");
        }

        private static void AppendMassTagString(System.Text.StringBuilder builder,
            string key, string value)
        {
            builder.Append(",\"");
            builder.Append(key);
            builder.Append("\":");
            LocalIncidentReports.Quote(builder, value);
        }

        private static void AppendMassTagPosition(System.Text.StringBuilder builder,
            bool available, Vector3 position)
        {
            if (!available)
            {
                builder.Append("null");
                return;
            }

            builder.Append('[');
            builder.Append(position.x.ToString("0.###", CultureInfo.InvariantCulture));
            builder.Append(',');
            builder.Append(position.y.ToString("0.###", CultureInfo.InvariantCulture));
            builder.Append(',');
            builder.Append(position.z.ToString("0.###", CultureInfo.InvariantCulture));
            builder.Append(']');
        }

        public void Tick(float deltaTime)
        {
            object? room = PhotonNetwork.CurrentRoom;
            _roomCodeSnapshot = Safe(PhotonNetwork.CurrentRoom?.Name ?? "", 48);
            if (!ReferenceEquals(room, _room))
            {
                _room = room;
                _motion.Clear();
                _lastEvent.Clear();
                _nextMotionSample = Time.unscaledTime + 0.2f;
            }

            if (room != null && _movementChecks && Time.unscaledTime >= _nextMotionSample)
            {
                _nextMotionSample = Time.unscaledTime + SampleInterval;
                try
                {
                    SampleRemoteMovement();
                }
                catch (Exception)
                {
                    // A transient rig-cache update should not interrupt the
                    // game's frame or the working anti-crash protection.
                    _motion.Clear();
                }
            }

            int processed = 0;
            while (processed++ < 24 && _pending.TryDequeue(out var observation))
            {
                float now = Time.unscaledTime;
                // One incident per detector and player per cooldown. A varying
                // reason must not defeat throttling and flood the logs.
                string key = observation.Type + "|" + observation.UserId + "|" + observation.RoomCode;
                if (_lastEvent.TryGetValue(key, out float previous) &&
                    now - previous < observation.Cooldown)
                {
                    continue;
                }

                _lastEvent[key] = now;
                // Review candidates are created regardless of file capture;
                // only a person can confirm or dismiss them later.
                if (_reviews.Offer(observation.Type, observation.UserId, observation.Player,
                    observation.Reason, observation.PeakHeadSpeed, observation.RoomCode))
                {
                    _hud.Show("Review candidate queued",
                        Safe(observation.Player, 20) + " | Open FACM > Incident Review", false);
                }

                string roomCode = observation.RoomCode;
                // In the OFF state, skip ALL new metadata formatting and
                // logging on the game thread. Detectors and VR alerts stay on.
                if (_saveEvidence.Value)
                {
                    Persist(observation, roomCode);
                    _reports.Save(observation.Type, observation.UserId, observation.Player,
                        observation.Reason, observation.PeakHeadSpeed, roomCode,
                        observation.HorizontalThreshold, observation.MovementClass);
                }

                if (_visualAlerts)
                {
                    if (observation.Type == "ANTICHEAT_SIGNAL")
                    {
                        // Don't treat normal game anti-cheat signals as safety alarms.
                        continue;
                    }
                    if (observation.Type == "MOVEMENT_ANOMALY")
                    {
                        _hud.Show("Unusual movement observed",
                            Safe(observation.Player, 20) + " | " + observation.Reason, true);
                    }
                    else
                    {
                        string attribution = string.IsNullOrEmpty(observation.UserId)
                            ? "Source not verified" : "Remote player identified";
                        _hud.Show("Unsafe network data blocked",
                            attribution + " | " + observation.Reason, true);
                    }
                }
            }

            string? writeError = _writer.TakeError();
            if (writeError != null)
            {
                _log("FACM evidence writer warning: " + writeError);
            }

            try
            {
                _hud.Tick(deltaTime, _visualAlerts);
            }
            catch (Exception)
            {
                // An optional notification visual must never stop gameplay.
                _visualAlerts = false;
            }
        }

        private void SampleRemoteMovement()
        {
            if (VRRigCache.Instance == null)
            {
                return;
            }

            float now = Time.unscaledTime;
            _seen.Clear();

            foreach (RigContainer container in VRRigCache.ActiveRigContainers)
            {
                if (container == null || !container.Initialized)
                {
                    continue;
                }

                VRRig rig = container.Rig;
                if (rig == null || rig.isLocal || !rig.gameObject.activeInHierarchy ||
                    rig.IsPlayerMeshHidden || rig.headMesh == null)
                {
                    continue;
                }

                var player = rig.Creator;
                if (player == null || player.IsLocal || string.IsNullOrEmpty(player.UserId))
                {
                    continue;
                }

                string id = player.UserId;
                _seen.Add(id);

                // Only inspect movement with recognized classic Tag/Infection
                // rules. Never assume custom modes share these speed limits.
                if (!MovementSpeedPolicy.TryGet(player, out MovementAllowance allowance))
                {
                    _motion.Remove(id);
                    continue;
                }

                Vector3 position = rig.headMesh.transform.position;
                if (!Finite(position))
                {
                    _motion.Remove(id);
                    continue;
                }

                if (!_motion.TryGetValue(id, out MotionSample? sample))
                {
                    if (_motion.Count >= 128)
                    {
                        continue;
                    }

                    sample = new MotionSample
                    {
                        Position = position,
                        Time = now,
                        LastAlert = -1000f,
                        Role = allowance.Role
                    };
                    _motion.Add(id, sample);
                    continue;
                }

                float dt = now - sample.Time;
                if (sample.Role != allowance.Role || dt < 0.004f || dt > 0.30f)
                {
                    // Never compare stale snapshots or unlike roles.
                    sample.OverspeedStartedAt = -1f;
                    sample.Highest = 0f;
                }
                else
                {
                    Vector3 movement = position - sample.Position;
                    float verticalSpeed = movement.y / dt;
                    float horizontalSpeed = MovementSpeedPolicy.HorizontalSpeed(
                        movement.x, movement.z, dt);
                    bool falling = verticalSpeed <=
                        MovementSpeedPolicy.FallingVerticalMetersPerSecond;
                    bool validSpeed = !float.IsInfinity(horizontalSpeed) &&
                        !float.IsNaN(horizontalSpeed);

                    // A Tag Gun may move the local player to the victim for
                    // only one or two frames. This separate, very high
                    // displacement threshold does not require sustained speed.
                    bool transient = !falling && validSpeed &&
                        new Vector2(movement.x, movement.z).magnitude >=
                            TransientMinimumMeters &&
                        horizontalSpeed >= Mathf.Max(
                            TransientMinimumMetersPerSecond,
                            allowance.HorizontalThreshold * 3f);

                    if (transient && now - sample.LastAlert > 60f)
                    {
                        sample.LastAlert = now;
                        FlagMovement(id,
                            AntiCheatMonitor.Clean(player.SanitizedNickName ??
                                player.NickName ?? "Player", 32),
                            horizontalSpeed, allowance.HorizontalThreshold,
                            allowance.Role, true);
                        sample.OverspeedStartedAt = -1f;
                        sample.Highest = 0f;
                    }
                    else if (!falling && validSpeed &&
                        horizontalSpeed > allowance.HorizontalThreshold)
                    {
                        if (sample.OverspeedStartedAt < 0f)
                        {
                            sample.OverspeedStartedAt = sample.Time;
                        }
                        sample.Highest = Mathf.Max(sample.Highest, horizontalSpeed);
                        if (now - sample.OverspeedStartedAt >= RequiredMovementDuration &&
                            now - sample.LastAlert > 60f)
                        {
                            sample.LastAlert = now;
                            FlagMovement(id,
                                AntiCheatMonitor.Clean(player.SanitizedNickName ??
                                    player.NickName ?? "Player", 32),
                                sample.Highest, allowance.HorizontalThreshold,
                                allowance.Role);
                            sample.OverspeedStartedAt = -1f;
                            sample.Highest = 0f;
                        }
                    }
                    else
                    {
                        sample.OverspeedStartedAt = -1f;
                        sample.Highest = 0f;
                    }
                }

                sample.Role = allowance.Role;
                sample.Position = position;
                sample.Time = now;
            }

            _expired.Clear();
            foreach (var pair in _motion)
            {
                if (!_seen.Contains(pair.Key))
                {
                    _expired.Add(pair.Key);
                }
            }

            foreach (string id in _expired)
            {
                _motion.Remove(id);
            }
        }

        private static bool Finite(Vector3 position)
        {
            return !float.IsNaN(position.x) && !float.IsInfinity(position.x) &&
                !float.IsNaN(position.y) && !float.IsInfinity(position.y) &&
                !float.IsNaN(position.z) && !float.IsInfinity(position.z);
        }

        private void Persist(Observation observation, string roomCode)
        {
            // Only format/enqueue on the Unity thread. All disk operations,
            // including log rotation, run on the bounded writer thread.
            string line = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture) + "\t" +
                Safe(observation.Type, 32) + "\t" +
                Safe(observation.UserId, 96) + "\t" +
                Safe(observation.Player, 40) + "\t" +
                Safe(observation.Reason, 180) + "\t" + Safe(roomCode, 48) + "\n";
            _writer.EnqueueTsv(line);
        }

        private static string Safe(string text, int limit)
        {
            if (string.IsNullOrEmpty(text))
            {
                return "";
            }

            var builder = new System.Text.StringBuilder(Math.Min(text.Length, limit));
            foreach (char character in text)
            {
                if (builder.Length >= limit)
                {
                    break;
                }
                if (!char.IsControl(character) && character != '\t')
                {
                    builder.Append(character);
                }
            }
            return builder.ToString();
        }

        public void Dispose()
        {
            _writer.Dispose();
            _hud.Dispose();
            _motion.Clear();
            _lastEvent.Clear();
            while (_pending.TryDequeue(out _))
            {
            }
        }
    }
}
