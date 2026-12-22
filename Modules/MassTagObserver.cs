using System;
using System.Collections.Generic;
using GorillaGameModes;
using Photon.Pun;
using Photon.Realtime;
using UnityEngine;

namespace FuckAllCheatersMenu.Modules
{
    // Passive room-state observer. This does not identify a tagger, send reports,
    // change infection state, or call Gorilla Tag's tagging methods.
    internal sealed class MassTagObserver : ILocalModule
    {
        private const float SampleInterval = 0.1f;
        private const float MaxSampleGap = 0.4f;
        private const float ContactAllowanceMeters = 6f;
        private const float MaxUncertainDisplacementMeters = 4f;
        private const float EventCooldown = 45f;
        private const int MinimumUnexplainedInfections = 2;
        private const int MaximumTrackedPlayers = 64;

        private readonly HashSet<string> _previousInfected = new();
        private readonly Dictionary<string, MassTagPlayer> _previousPlayers = new();
        private object? _lastRoom;
        private GorillaTagManager? _lastTagManager;
        private bool _hasBaseline;
        private bool _enabled = true;
        private float _nextSampleTime;
        private float _lastSampleTime;
        private float _lastAnomalyAt = -1000f;
        private float _nextErrorLog;

        internal Action<MassTagEvidence>? OnRoomAnomaly { get; set; }

        public void Register(ModuleManager manager)
        {
            manager.Register("Safety", new MenuEntry("Mass Tag Evidence", () =>
            {
                _enabled = !_enabled;
                ResetBaseline();
                manager.Status = _enabled
                    ? "Mass Tag observer ON (room-wide, unverified)"
                    : "Mass Tag observer OFF";
            }, () => _enabled));
        }

        public void Tick(float deltaTime)
        {
            float now = Time.unscaledTime;
            object? room = PhotonNetwork.CurrentRoom;
            GorillaTagManager? manager =
                GorillaGameManager.instance as GorillaTagManager;

            if (!ReferenceEquals(room, _lastRoom) ||
                !ReferenceEquals(manager, _lastTagManager))
            {
                _lastRoom = room;
                _lastTagManager = manager;
                ResetBaseline();
                _lastAnomalyAt = -1000f;
                _nextSampleTime = now + 0.75f;
            }

            // Exactly the regular Infection manager, not classic Tag, Hunt,
            // special variants, or other game modes with different rules.
            if (!_enabled || room == null || manager == null ||
                manager.GetType() != typeof(GorillaTagManager) ||
                manager.isCurrentlyTag)
            {
                ResetBaseline();
                return;
            }

            if (now < _nextSampleTime)
            {
                return;
            }

            _nextSampleTime = now + SampleInterval;

            try
            {
                Sample(manager, now);
            }
            catch (Exception error)
            {
                // A game-build incompatibility must not interrupt other modules
                // or any native game tagging and network methods.
                ResetBaseline();
                _nextSampleTime = now + 2f;
                if (now >= _nextErrorLog)
                {
                    _nextErrorLog = now + 60f;
                    Debug.LogWarning("[FACM] Mass Tag observer unavailable: " + error.Message);
                }
            }
        }

        private void Sample(GorillaTagManager manager, float now)
        {
            var players = new Dictionary<string, MassTagPlayer>();
            var infected = new HashSet<string>();

            foreach (Player player in PhotonNetwork.PlayerList)
            {
                if (player == null || string.IsNullOrEmpty(player.UserId))
                {
                    continue;
                }

                if (!players.ContainsKey(player.UserId))
                {
                    players.Add(player.UserId, new MassTagPlayer(
                        player.UserId, player.NickName ?? "", player.ActorNumber));
                }
            }

            if (players.Count == 0 || players.Count > MaximumTrackedPlayers)
            {
                ResetBaseline();
                return;
            }

            foreach (NetPlayer player in manager.currentInfected)
            {
                if (player == null || string.IsNullOrEmpty(player.UserId) ||
                    !players.TryGetValue(player.UserId, out MassTagPlayer? record))
                {
                    // Partially initialized or changing roster. Do not infer
                    // abnormal tagging from an incomplete infection snapshot.
                    ResetBaseline();
                    return;
                }

                infected.Add(player.UserId);
                record.Infected = true;
            }

            // Capture snapshots of remote player heads. No physics probes,
            // tag calls, or remote network requests are made.
            if (VRRigCache.Instance != null)
            {
                foreach (RigContainer container in VRRigCache.ActiveRigContainers)
                {
                    if (container == null || !container.Initialized)
                    {
                        continue;
                    }

                    VRRig rig = container.Rig;
                    if (rig == null || !rig.gameObject.activeInHierarchy ||
                        rig.headMesh == null || rig.Creator == null ||
                        string.IsNullOrEmpty(rig.Creator.UserId))
                    {
                        continue;
                    }

                    if (players.TryGetValue(rig.Creator.UserId, out MassTagPlayer? record))
                    {
                        Vector3 position = rig.headMesh.transform.position;
                        if (IsFinite(position))
                        {
                            record.Position = position;
                            record.HasPosition = true;
                        }
                    }
                }
            }

            // The local player may not have a normal remote VRRig in the cache.
            // Use the known local body position with a deliberately generous
            // contact radius; never infer precise hand collisions from this.
            Player? local = PhotonNetwork.LocalPlayer;
            if (local != null && !string.IsNullOrEmpty(local.UserId) &&
                players.TryGetValue(local.UserId, out MassTagPlayer? localRecord) &&
                GorillaTagger.Instance != null && GorillaTagger.Instance.bodyCollider != null)
            {
                Vector3 position = GorillaTagger.Instance.bodyCollider.transform.position;
                if (IsFinite(position))
                {
                    localRecord.Position = position;
                    localRecord.HasPosition = true;
                }
            }

            if (!_hasBaseline || now - _lastSampleTime > MaxSampleGap ||
                _previousPlayers.Count != players.Count ||
                !SameRoster(players) || !PreviousInfectionsStillPresent(infected))
            {
                EstablishBaseline(players, infected, now);
                return;
            }

            var newlyInfected = new HashSet<string>(infected);
            newlyInfected.ExceptWith(_previousInfected);

            if (newlyInfected.Count >= MinimumUnexplainedInfections &&
                _previousInfected.Count > 0 && now - _lastAnomalyAt >= EventCooldown)
            {
                EvaluateProximity(players, newlyInfected, now);
            }

            EstablishBaseline(players, infected, now);
        }

        private bool SameRoster(Dictionary<string, MassTagPlayer> players)
        {
            foreach (string id in _previousPlayers.Keys)
            {
                if (!players.ContainsKey(id))
                {
                    return false;
                }
            }

            return true;
        }

        private bool PreviousInfectionsStillPresent(HashSet<string> infected)
        {
            foreach (string id in _previousInfected)
            {
                if (!infected.Contains(id))
                {
                    // Round reset, a reconciliation, or a changed game state.
                    return false;
                }
            }

            return true;
        }

        private void EvaluateProximity(Dictionary<string, MassTagPlayer> players,
            HashSet<string> newlyInfected, float now)
        {
            // Missing poses or a large interpolation jump make the spatial
            // inference inconclusive. Err on the side of not flagging.
            foreach (string id in _previousInfected)
            {
                if (!HasReliablePair(id, players))
                {
                    return;
                }
            }

            foreach (string id in newlyInfected)
            {
                if (!HasReliablePair(id, players))
                {
                    return;
                }
            }

            // Infection can spread from a previously infected player to a
            // nearby group within the same sample. Propagate reachability
            // through that group instead of treating each new infection as
            // an independent impossible tag.
            var reachable = new HashSet<string>(_previousInfected);
            bool changed;
            do
            {
                changed = false;
                foreach (string id in newlyInfected)
                {
                    if (reachable.Contains(id))
                    {
                        continue;
                    }

                    bool nearReachable = false;
                    foreach (string known in reachable)
                    {
                        if (CouldHaveContact(id, known, players))
                        {
                            nearReachable = true;
                            break;
                        }
                    }

                    if (nearReachable)
                    {
                        reachable.Add(id);
                        changed = true;
                    }
                }
            }
            while (changed);

            var unreachable = new HashSet<string>(newlyInfected);
            unreachable.ExceptWith(reachable);
            if (unreachable.Count < MinimumUnexplainedInfections)
            {
                return;
            }

            string roomCode = PhotonNetwork.CurrentRoom?.Name ?? "";
            Player? master = PhotonNetwork.MasterClient;
            var allPlayers = new List<MassTagPlayer>(players.Values);
            foreach (MassTagPlayer player in allPlayers)
            {
                player.NewlyInfected = newlyInfected.Contains(player.UserId);
                player.SpatiallyUnexplained = unreachable.Contains(player.UserId);
                if (_previousPlayers.TryGetValue(player.UserId, out MassTagPlayer? old))
                {
                    player.PreviousPosition = old.Position;
                    player.HasPreviousPosition = old.HasPosition;
                }
            }

            _lastAnomalyAt = now;
            OnRoomAnomaly?.Invoke(new MassTagEvidence(
                roomCode,
                DateTime.UtcNow,
                now - _lastSampleTime,
                ContactAllowanceMeters,
                _previousInfected.Count,
                newlyInfected.Count,
                unreachable.Count,
                master?.UserId ?? "",
                master?.ActorNumber ?? 0,
                allPlayers));
        }

        private bool HasReliablePair(string id,
            Dictionary<string, MassTagPlayer> current)
        {
            if (!current.TryGetValue(id, out MassTagPlayer? latest) ||
                !_previousPlayers.TryGetValue(id, out MassTagPlayer? prior) ||
                !latest.HasPosition || !prior.HasPosition)
            {
                return false;
            }

            // If a rig has moved this far in one observation window, the
            // client cannot reliably infer whether contact occurred between
            // samples. This also limits false positives from teleports.
            return Vector3.Distance(latest.Position, prior.Position) <=
                MaxUncertainDisplacementMeters;
        }

        private bool CouldHaveContact(string first, string second,
            Dictionary<string, MassTagPlayer> current)
        {
            MassTagPlayer a = current[first];
            MassTagPlayer b = current[second];
            MassTagPlayer oldA = _previousPlayers[first];
            MassTagPlayer oldB = _previousPlayers[second];
            return Vector3.Distance(a.Position, b.Position) <= ContactAllowanceMeters ||
                Vector3.Distance(oldA.Position, oldB.Position) <= ContactAllowanceMeters;
        }

        private void EstablishBaseline(Dictionary<string, MassTagPlayer> players,
            HashSet<string> infected, float now)
        {
            _previousPlayers.Clear();
            foreach (var entry in players)
            {
                _previousPlayers.Add(entry.Key, entry.Value);
            }

            _previousInfected.Clear();
            _previousInfected.UnionWith(infected);
            _lastSampleTime = now;
            _hasBaseline = true;
        }

        private void ResetBaseline()
        {
            _previousPlayers.Clear();
            _previousInfected.Clear();
            _lastSampleTime = 0f;
            _hasBaseline = false;
        }

        private static bool IsFinite(Vector3 value)
        {
            return !float.IsNaN(value.x) && !float.IsInfinity(value.x) &&
                !float.IsNaN(value.y) && !float.IsInfinity(value.y) &&
                !float.IsNaN(value.z) && !float.IsInfinity(value.z);
        }
    }

    // One immutable-in-meaning copy per anomaly. Never mutate this snapshot
    // after submitting it to the local evidence writer.
    internal sealed class MassTagPlayer
    {
        internal readonly string UserId;
        internal readonly string PlayerName;
        internal readonly int ActorNumber;
        internal bool Infected;
        internal bool NewlyInfected;
        internal bool SpatiallyUnexplained;
        internal bool HasPosition;
        internal Vector3 Position;
        internal bool HasPreviousPosition;
        internal Vector3 PreviousPosition;

        internal MassTagPlayer(string userId, string playerName, int actorNumber)
        {
            UserId = userId;
            PlayerName = playerName;
            ActorNumber = actorNumber;
        }
    }

    internal sealed class MassTagEvidence
    {
        internal readonly string RoomCode;
        internal readonly DateTime ObservedUtc;
        internal readonly float SampleWindowSeconds;
        internal readonly float ContactAllowanceMeters;
        internal readonly int PreviousInfectedCount;
        internal readonly int NewlyInfectedCount;
        internal readonly int SpatiallyUnexplainedCount;
        internal readonly string MasterUserId;
        internal readonly int MasterActorNumber;
        internal readonly List<MassTagPlayer> Players;

        internal MassTagEvidence(string roomCode, DateTime observedUtc,
            float sampleWindowSeconds, float contactAllowanceMeters,
            int previousInfectedCount, int newlyInfectedCount,
            int spatiallyUnexplainedCount, string masterUserId,
            int masterActorNumber, List<MassTagPlayer> players)
        {
            RoomCode = roomCode;
            ObservedUtc = observedUtc;
            SampleWindowSeconds = sampleWindowSeconds;
            ContactAllowanceMeters = contactAllowanceMeters;
            PreviousInfectedCount = previousInfectedCount;
            NewlyInfectedCount = newlyInfectedCount;
            SpatiallyUnexplainedCount = spatiallyUnexplainedCount;
            MasterUserId = masterUserId;
            MasterActorNumber = masterActorNumber;
            Players = players;
        }
    }
}
