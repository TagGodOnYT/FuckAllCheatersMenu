using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using ExitGames.Client.Photon;
using Photon.Pun;
using Photon.Realtime;
using UnityEngine;

namespace FuckAllCheatersMenu.Modules
{
    // Passive Photon observations. A missing RPC or serialized update never
    // proves a crash, an intentional logout, ghost mode, or a cheating client.
    internal sealed class DisconnectObserver : ILocalModule, IOnEventCallback,
        IInRoomCallbacks, IDisposable
    {
        private const byte RpcEventCode = 200;
        private const byte StateEventCode = 201;
        private const byte ReliableStateEventCode = 206;
        private const float StateRegularGapSeconds = 1.0f;
        // An active pose stream immediately before departure is the only
        // candidate we keep. Long silent periods are intentionally ignored.
        private const float ResponsiveBeforeLeaveSeconds = 0.75f;
        private const int MinRegularStateStreak = 6;
        private const float RosterRefreshSeconds = 1f;
        private const float PositionSampleSeconds = 0.05f;
        private const float RecentVisualMotionSeconds = 0.75f;
        private const float MaximumPositionAgeSeconds = 1.0f;
        private const float StaffArrivalWindowSeconds = 10f;

        private sealed class Activity
        {
            internal readonly int Actor;
            internal readonly string UserId;
            internal string Name;
            internal int RpcEvents;
            internal int StateEvents;
            internal int StateStreak;
            internal float LastRpcAt = -1f;
            internal float LastStateAt = -1f;
            internal Vector3 LastPosition;
            internal float LastPoseAt = -1f;
            internal float LastVisualMotionAt = -1f;
            internal int RecentVisualMotionSamples;

            internal Activity(Player player)
            {
                Actor = player.ActorNumber;
                UserId = player.UserId ?? "";
                Name = player.NickName ?? "Player";
            }
        }

        private readonly Dictionary<int, Activity> _players = new();
        private readonly Queue<RemoteDepartureEvidence> _departures = new();
        private readonly DepartureLocationPolicy _location = new();
        private readonly HashSet<string> _verifiedStaffIds = new(StringComparer.Ordinal);
        private readonly ConfigEntry<string> _staffIdsSetting;
        private string _mostRecentStaffId = "";
        private float _lastVerifiedStaffJoinAt = -1f;
        private float _nextPoseSample;
        private object? _room;
        private string _roomCode = "";
        private float _nextRosterRefresh;
        private bool _enabled = true;
        private bool _registered;
        private readonly Action<string> _log;

        internal Action<RemoteDepartureEvidence>? OnDeparture { get; set; }

        internal DisconnectObserver(Action<string> log, ConfigEntry<string> staffIdsSetting)
        {
            _log = log;
            _staffIdsSetting = staffIdsSetting;
        }

        private void LoadStaffIds()
        {
            _verifiedStaffIds.Clear();
            foreach (string value in _staffIdsSetting.Value.Split(
                new[] { ',', ';', '\n', '\r', ' ' },
                StringSplitOptions.RemoveEmptyEntries))
            {
                string id = value.Trim();
                if (id.Length > 0 && id.Length <= 128)
                {
                    _verifiedStaffIds.Add(id);
                }
            }
        }

        public void Register(ModuleManager manager)
        {
            manager.Register("Diagnostics", new MenuEntry("Departure Coverage", () =>
            {
                manager.Status = "Exit triggers: " + _location.ExitTriggerCount +
                    " | PC terminals: " + _location.ComputerCount +
                    " | types: " +
                    (_location.ExitComponentAvailable ? "exit OK" : "exit missing") + "/" +
                    (_location.ComputerComponentAvailable ? "PC OK" : "PC missing") +
                    " | trusted staff IDs: " + _verifiedStaffIds.Count;
            }));

            manager.Register("Safety", new MenuEntry("Disconnect Evidence", () =>
            {
                _enabled = !_enabled;
                _players.Clear();
                _departures.Clear();
                _location.Reset();
                _mostRecentStaffId = "";
                _lastVerifiedStaffJoinAt = -1f;
                _room = null;
                manager.Status = _enabled
                    ? "Passive disconnect observations ON"
                    : "Passive disconnect observations OFF";
            }, () => _enabled));

            try
            {
                LoadStaffIds();
                PhotonNetwork.AddCallbackTarget(this);
                _registered = true;
            }
            catch (Exception error)
            {
                _log("Disconnect observer unavailable: " + error.Message);
                _enabled = false;
            }
        }

        public void Tick(float deltaTime)
        {
            if (!_enabled || !_registered)
            {
                return;
            }

            object? room = PhotonNetwork.CurrentRoom;
            if (!ReferenceEquals(_room, room))
            {
                _room = room;
                _roomCode = PhotonNetwork.CurrentRoom?.Name ?? "";
                _players.Clear();
                _departures.Clear();
                _location.Reset();
                _mostRecentStaffId = "";
                _lastVerifiedStaffJoinAt = -1f;
                _nextPoseSample = 0f;
                _nextRosterRefresh = 0f;
            }

            if (room != null && Time.unscaledTime >= _nextRosterRefresh)
            {
                _nextRosterRefresh = Time.unscaledTime + RosterRefreshSeconds;
                foreach (Player player in PhotonNetwork.PlayerList)
                {
                    if (player != null && !player.IsLocal && player.ActorNumber > 0)
                    {
                        IncludePlayer(player);
                    }
                }
            }

            if (room != null)
            {
                try
                {
                    _location.Refresh(_roomCode, Time.unscaledTime);
                    if (Time.unscaledTime >= _nextPoseSample)
                    {
                        _nextPoseSample = Time.unscaledTime + PositionSampleSeconds;
                        SamplePlayerPositions();
                    }
                }
                catch (Exception)
                {
                    // Scenes and rig caches may be changing mid-frame.
                    // This observer must not break the menu or anti-crash loop.
                    _location.Reset();
                }
            }

            // Photon callbacks only capture a snapshot. Evaluate scene objects
            // and send evidence to the normal module on Unity's update loop.
            for (int i = 0; i < 8 && _departures.Count > 0; i++)
            {
                RemoteDepartureEvidence eventSnapshot = _departures.Dequeue();
                try
                {
                    if (!eventSnapshot.HasLastPosition ||
                        eventSnapshot.PositionAgeSeconds > MaximumPositionAgeSeconds)
                    {
                        continue;
                    }

                    LocationCheck location = _location.Assess(eventSnapshot.LastPosition);
                    eventSnapshot.HasLocationCoverage = location.HasCoverage;
                    eventSnapshot.NearExit = location.NearExit;
                    eventSnapshot.NearComputer = location.NearComputer;
                    eventSnapshot.ExitTriggerCount = location.ExitTriggerCount;
                    eventSnapshot.ComputerCount = location.ComputerCount;
                    eventSnapshot.ExitComponentAvailable = _location.ExitComponentAvailable;
                    eventSnapshot.ComputerComponentAvailable = _location.ComputerComponentAvailable;
                    eventSnapshot.NearestExitMeters = location.DistanceToExitMeters;
                    eventSnapshot.NearestComputerMeters = location.DistanceToComputerMeters;

                    // Near a recognized legal transition: ignore. When map
                    // coverage is incomplete, keep context UNKNOWN, not
                    // evidence that there was no legitimate exit.
                    if (location.NearExit || location.NearComputer)
                    {
                        continue;
                    }

                    // A normal quit, menu leave, crash, or headset disconnect
                    // may occur anywhere. Distance from a computer alone is
                    // NEVER evidence of a mod menu. Keep staff timing as a
                    // separate unverified detail, not an accusation.
                    eventSnapshot.Classification =
                        !eventSnapshot.WasResponsiveAtDeparture
                            ? "unclassified_departure_responsiveness_unknown"
                        : !location.HasCoverage
                            ? "unclassified_departure_map_coverage_incomplete"
                            : "unclassified_departure_cause_unknown";
                    OnDeparture?.Invoke(eventSnapshot);
                }
                catch (Exception error)
                {
                    _log("Disconnect evidence processing failed: " + error.Message);
                }
            }
        }

        private void IncludePlayer(Player player)
        {
            if (!_players.TryGetValue(player.ActorNumber, out Activity? active) ||
                active.UserId != (player.UserId ?? ""))
            {
                _players[player.ActorNumber] = new Activity(player);
            }
            else
            {
                active.Name = player.NickName ?? active.Name;
            }
        }

        private void SamplePlayerPositions()
        {
            if (VRRigCache.Instance == null)
            {
                return;
            }

            float now = Time.unscaledTime;
            foreach (RigContainer container in VRRigCache.ActiveRigContainers)
            {
                if (container == null || !container.Initialized ||
                    container.Rig == null)
                {
                    continue;
                }

                VRRig rig = container.Rig;
                if (rig.isLocal || !rig.gameObject.activeInHierarchy ||
                    rig.Creator == null || rig.headMesh == null)
                {
                    continue;
                }

                if (!_players.TryGetValue(rig.Creator.ActorNumber, out Activity? activity) ||
                    activity.UserId != (rig.Creator.UserId ?? ""))
                {
                    continue;
                }

                Vector3 position = rig.headMesh.transform.position;
                if (float.IsNaN(position.x) || float.IsInfinity(position.x) ||
                    float.IsNaN(position.y) || float.IsInfinity(position.y) ||
                    float.IsNaN(position.z) || float.IsInfinity(position.z))
                {
                    continue;
                }

                // An actively changing remote pose is useful when a game
                // build does not expose individual state events through
                // PUN's normal event callback. A stationary pose alone isn't
                // proof that the player's client is responding.
                if (activity.LastPoseAt >= 0f)
                {
                    float moved = Vector3.Distance(activity.LastPosition, position);
                    if (moved > 0.035f &&
                        now - activity.LastPoseAt < 0.4f)
                    {
                        if (now - activity.LastVisualMotionAt > 0.5f)
                        {
                            activity.RecentVisualMotionSamples = 0;
                        }
                        activity.RecentVisualMotionSamples++;
                        activity.LastVisualMotionAt = now;
                    }
                }
                activity.LastPosition = position;
                activity.LastPoseAt = now;
            }
        }

        public void OnEvent(EventData photonEvent)
        {
            if (!_enabled || !PhotonNetwork.InRoom ||
                !ReferenceEquals(_room, PhotonNetwork.CurrentRoom))
            {
                return;
            }

            byte code = photonEvent.Code;
            if (code != RpcEventCode && code != StateEventCode &&
                code != ReliableStateEventCode)
            {
                return;
            }

            int actor = photonEvent.Sender;
            if (actor <= 0 || (PhotonNetwork.LocalPlayer != null &&
                actor == PhotonNetwork.LocalPlayer.ActorNumber) ||
                !_players.TryGetValue(actor, out Activity? player))
            {
                return;
            }

            float now = Time.unscaledTime;
            if (code == RpcEventCode)
            {
                player.RpcEvents++;
                player.LastRpcAt = now;
                return;
            }

            if (player.LastStateAt >= 0f &&
                now - player.LastStateAt <= StateRegularGapSeconds)
            {
                player.StateStreak++;
            }
            else
            {
                player.StateStreak = 1;
            }

            player.LastStateAt = now;
            player.StateEvents++;
        }

        public void OnPlayerEnteredRoom(Player newPlayer)
        {
            if (_enabled && _room != null &&
                ReferenceEquals(_room, PhotonNetwork.CurrentRoom) &&
                newPlayer != null && !newPlayer.IsLocal)
            {
                IncludePlayer(newPlayer);

                // Only exact local allowlist IDs qualify as verified staff.
                // Nicknames and cosmetics can be impersonated.
                if (!string.IsNullOrEmpty(newPlayer.UserId) &&
                    _verifiedStaffIds.Contains(newPlayer.UserId))
                {
                    _mostRecentStaffId = newPlayer.UserId;
                    _lastVerifiedStaffJoinAt = Time.unscaledTime;
                }
            }
        }

        public void OnPlayerLeftRoom(Player otherPlayer)
        {
            if (!_enabled || _room == null || otherPlayer == null ||
                otherPlayer.IsLocal || !PhotonNetwork.InRoom ||
                !ReferenceEquals(_room, PhotonNetwork.CurrentRoom))
            {
                return;
            }

            float now = Time.unscaledTime;
            _players.TryGetValue(otherPlayer.ActorNumber, out Activity? previous);
            _players.Remove(otherPlayer.ActorNumber);
            if (otherPlayer.UserId == _mostRecentStaffId)
            {
                _mostRecentStaffId = "";
                _lastVerifiedStaffJoinAt = -1f;
                return;
            }

            // Do not rely exclusively on PUN event 201/206 visibility. Some
            // game builds aggregate or route rig serialization differently.
            // A recently moving remote rig is a fallback observation, but
            // never proof of a healthy connection or mod-menu activity.
            if (previous == null || otherPlayer.IsInactive ||
                _departures.Count >= 32)
            {
                return;
            }

            bool networkResponsive = previous.StateStreak >= MinRegularStateStreak &&
                previous.LastStateAt >= 0f &&
                now - previous.LastStateAt <= ResponsiveBeforeLeaveSeconds;
            bool visuallyResponsive = previous.RecentVisualMotionSamples >= 2 &&
                previous.LastVisualMotionAt >= 0f &&
                now - previous.LastVisualMotionAt <= RecentVisualMotionSeconds;

            // When Photon state events are unavailable, preserve a very
            // recent visible-rig departure as UNKNOWN rather than dropping
            // the event. Do not claim it remained responsive or avoided staff.
            bool visualOnly = !networkResponsive && !visuallyResponsive &&
                previous.LastPoseAt >= 0f &&
                now - previous.LastPoseAt <= 0.25f;
            if (!networkResponsive && !visuallyResponsive && !visualOnly)
            {
                return;
            }

            float? stateGap = previous.LastStateAt >= 0f
                ? Mathf.Max(0f, now - previous.LastStateAt) : null;
            float? rpcGap = previous.LastRpcAt >= 0f
                ? Mathf.Max(0f, now - previous.LastRpcAt) : null;

            // Ordinary Leave Room and a mod-triggered leave can both produce
            // exactly this pattern. Keep it as an unverified observation.
            var snapshot = new RemoteDepartureEvidence(
                DateTime.UtcNow, _roomCode,
                otherPlayer.UserId ?? previous.UserId,
                otherPlayer.NickName ?? previous.Name,
                otherPlayer.ActorNumber, false,
                previous.RpcEvents, previous.StateEvents,
                previous.StateStreak, rpcGap, stateGap,
                "responsive_departure_unverified",
                networkResponsive || visuallyResponsive);
            snapshot.ResponsivenessSource = networkResponsive
                ? "recent_serialized_state_events"
                : visuallyResponsive ? "recent_visible_rig_motion"
                    : "recent_visible_rig_only_activity_unknown";

            if (previous.LastPoseAt >= 0f)
            {
                snapshot.HasLastPosition = true;
                snapshot.LastPosition = previous.LastPosition;
                snapshot.PositionAgeSeconds = Mathf.Max(0f, now - previous.LastPoseAt);
            }

            if (_lastVerifiedStaffJoinAt >= 0f &&
                now >= _lastVerifiedStaffJoinAt &&
                now - _lastVerifiedStaffJoinAt <= StaffArrivalWindowSeconds &&
                IsStaffStillInRoom(_mostRecentStaffId))
            {
                snapshot.VerifiedStaffUserId = _mostRecentStaffId;
                snapshot.StaffJoinedSecondsAgo = now - _lastVerifiedStaffJoinAt;
            }

            _departures.Enqueue(snapshot);
        }

        private bool IsStaffStillInRoom(string id)
        {
            if (string.IsNullOrEmpty(id))
            {
                return false;
            }

            foreach (Player player in PhotonNetwork.PlayerList)
            {
                if (player != null && player.UserId == id)
                {
                    return true;
                }
            }

            return false;
        }

        public void OnRoomPropertiesUpdate(Hashtable propertiesThatChanged)
        {
        }

        public void OnPlayerPropertiesUpdate(Player targetPlayer, Hashtable changedProps)
        {
        }

        public void OnMasterClientSwitched(Player newMasterClient)
        {
        }

        public void Dispose()
        {
            if (_registered)
            {
                PhotonNetwork.RemoveCallbackTarget(this);
                _registered = false;
            }

            _players.Clear();
            _departures.Clear();
            _location.Reset();
            OnDeparture = null;
        }
    }

    internal sealed class RemoteDepartureEvidence
    {
        internal readonly DateTime ObservedUtc;
        internal readonly string RoomCode;
        internal readonly string UserId;
        internal readonly string PlayerName;
        internal readonly int ActorNumber;
        internal readonly bool BecameInactive;
        internal readonly int RpcEventsObserved;
        internal readonly int StateEventsObserved;
        internal readonly int RecentStateStreak;
        internal readonly float? SecondsSinceLastRpc;
        internal readonly float? SecondsSinceLastState;
        internal string Classification;
        internal string ResponsivenessSource = "";
        internal bool HasLastPosition;
        internal Vector3 LastPosition;
        internal float PositionAgeSeconds;
        internal bool HasLocationCoverage;
        internal bool NearExit;
        internal bool NearComputer;
        internal float NearestExitMeters;
        internal float NearestComputerMeters;
        internal int ExitTriggerCount;
        internal int ComputerCount;
        internal bool ExitComponentAvailable;
        internal bool ComputerComponentAvailable;
        internal string VerifiedStaffUserId = "";
        internal float? StaffJoinedSecondsAgo;
        internal readonly bool WasResponsiveAtDeparture;

        internal RemoteDepartureEvidence(DateTime observedUtc, string roomCode,
            string userId, string playerName, int actorNumber, bool becameInactive,
            int rpcEventsObserved, int stateEventsObserved, int recentStateStreak,
            float? secondsSinceLastRpc, float? secondsSinceLastState,
            string classification, bool wasResponsiveAtDeparture)
        {
            ObservedUtc = observedUtc;
            RoomCode = roomCode;
            UserId = userId;
            PlayerName = playerName;
            ActorNumber = actorNumber;
            BecameInactive = becameInactive;
            RpcEventsObserved = rpcEventsObserved;
            StateEventsObserved = stateEventsObserved;
            RecentStateStreak = recentStateStreak;
            SecondsSinceLastRpc = secondsSinceLastRpc;
            SecondsSinceLastState = secondsSinceLastState;
            Classification = classification;
            WasResponsiveAtDeparture = wasResponsiveAtDeparture;
        }
    }
}
