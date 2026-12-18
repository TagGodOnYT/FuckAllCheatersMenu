using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using BepInEx.Configuration;
using Photon.Pun;
using UnityEngine;

namespace FuckAllCheatersMenu
{
    // Client-side observations, not server-side verdicts or proof of a cheat.
    // User IDs and reasons are stored locally; never sent to other players.
    internal sealed class SafetyEvidence : ILocalModule, IDisposable
    {
        private const float SampleInterval = 0.25f;
        private const int RequiredConsecutiveSamples = 3;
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
            internal int Consecutive;
            internal float Highest;
            internal float LastAlert;
            internal string Role = "";
        }

        public SafetyEvidence(VrSafetyNotifications hud, Action<string> log, string path,
            string reportPath, ConfigEntry<bool> saveEvidence)
        {
            _hud = hud;
            _log = log;
            _saveEvidence = saveEvidence;
            _writer = new IncidentFileWriter(path, reportPath);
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

            manager.Register("Safety", new MenuEntry("Report File Status", () =>
            {
                manager.Status = (_saveEvidence.Value ? "Logging ON | " : "Logging OFF | ") +
                    _reports.WrittenCount + " JSON reports written";
            }));
        }

        public void AntiCheatSignal(string userId, string player, string reason, int count)
        {
            if (_pending.Count >= 256 || string.IsNullOrEmpty(userId) || count <= 1)
            {
                return;
            }

            // Only a higher *local observed-call count* generates a review
            // candidate. This is not evidence of backend acceptance.
            string detail = "Observed SendReport calls increased to " +
                count.ToString(CultureInfo.InvariantCulture) + ": " + Safe(reason, 90);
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
            float threshold, string role)
        {
            if (_pending.Count >= 256)
            {
                return;
            }

            string reason = "Sustained horizontal head speed " +
                speed.ToString("F1", CultureInfo.InvariantCulture) + " m/s exceeds " +
                threshold.ToString("F1", CultureInfo.InvariantCulture) + " m/s " +
                role + " allowance (3 samples; falling excluded; unverified)";
            _pending.Enqueue(new Observation("MOVEMENT_ANOMALY", id, name,
                reason, 60f, speed, _roomCodeSnapshot, threshold, role));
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
                _nextMotionSample = Time.unscaledTime + 2f;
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
                if (sample.Role != allowance.Role || dt < 0.16f || dt > 0.9f)
                {
                    // Reset across role changes, stalled frame updates and
                    // fresh snapshots; don't combine unlike contexts.
                    sample.Consecutive = 0;
                    sample.Highest = 0f;
                }
                else
                {
                    Vector3 movement = position - sample.Position;
                    float verticalSpeed = movement.y / dt;
                    float horizontalSpeed = MovementSpeedPolicy.HorizontalSpeed(
                        movement.x, movement.z, dt);

                    // Gravity is not cheating: ignore sustained descending
                    // movement altogether instead of letting falling speed
                    // produce a fake extreme head-velocity reading.
                    bool falling = verticalSpeed <=
                        MovementSpeedPolicy.FallingVerticalMetersPerSecond;
                    if (!falling && !float.IsInfinity(horizontalSpeed) &&
                        !float.IsNaN(horizontalSpeed) &&
                        horizontalSpeed > allowance.HorizontalThreshold)
                    {
                        sample.Consecutive++;
                        sample.Highest = Mathf.Max(sample.Highest, horizontalSpeed);
                    }
                    else
                    {
                        sample.Consecutive = 0;
                        sample.Highest = 0f;
                    }

                    if (sample.Consecutive >= RequiredConsecutiveSamples &&
                        now - sample.LastAlert > 60f)
                    {
                        sample.LastAlert = now;
                        FlagMovement(id,
                            AntiCheatMonitor.Clean(player.SanitizedNickName ?? player.NickName ?? "Player", 32),
                            sample.Highest, allowance.HorizontalThreshold,
                            allowance.Role);
                        sample.Consecutive = 0;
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
