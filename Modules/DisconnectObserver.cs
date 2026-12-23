using System;
using System.Collections.Generic;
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
        private const float PreLeaveSilenceSeconds = 2.5f;
        private const float MaxRelevantSilenceSeconds = 30f;
        private const int MinRegularStateStreak = 6;
        private const float RosterRefreshSeconds = 1f;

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

            internal Activity(Player player)
            {
                Actor = player.ActorNumber;
                UserId = player.UserId ?? "";
                Name = player.NickName ?? "Player";
            }
        }

        private readonly Dictionary<int, Activity> _players = new();
        private readonly Queue<RemoteDepartureEvidence> _departures = new();
        private object? _room;
        private string _roomCode = "";
        private float _nextRosterRefresh;
        private bool _enabled = true;
        private bool _registered;
        private readonly Action<string> _log;

        internal Action<RemoteDepartureEvidence>? OnDeparture { get; set; }

        internal DisconnectObserver(Action<string> log)
        {
            _log = log;
        }

        public void Register(ModuleManager manager)
        {
            manager.Register("Safety", new MenuEntry("Disconnect Evidence", () =>
            {
                _enabled = !_enabled;
                _players.Clear();
                _departures.Clear();
                _room = null;
                manager.Status = _enabled
                    ? "Passive disconnect observations ON"
                    : "Passive disconnect observations OFF";
            }, () => _enabled));

            try
            {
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

            // No file IO or JSON formatting in Photon callbacks.
            for (int i = 0; i < 8 && _departures.Count > 0; i++)
            {
                RemoteDepartureEvidence eventSnapshot = _departures.Dequeue();
                try
                {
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
            if (_enabled && _room != null && newPlayer != null && !newPlayer.IsLocal)
            {
                IncludePlayer(newPlayer);
            }
        }

        public void OnPlayerLeftRoom(Player otherPlayer)
        {
            if (!_enabled || _room == null || otherPlayer == null ||
                otherPlayer.IsLocal || !PhotonNetwork.InRoom)
            {
                return;
            }

            float now = Time.unscaledTime;
            _players.TryGetValue(otherPlayer.ActorNumber, out Activity? previous);
            _players.Remove(otherPlayer.ActorNumber);

            if (_departures.Count >= 32)
            {
                return;
            }

            float? stateGap = previous != null && previous.LastStateAt >= 0f
                ? Mathf.Max(0f, now - previous.LastStateAt) : null;
            float? rpcGap = previous != null && previous.LastRpcAt >= 0f
                ? Mathf.Max(0f, now - previous.LastRpcAt) : null;
            bool observedRegularState = previous != null &&
                previous.StateStreak >= MinRegularStateStreak;
            bool streamStopped = observedRegularState && stateGap.HasValue &&
                stateGap.Value >= PreLeaveSilenceSeconds &&
                stateGap.Value <= MaxRelevantSilenceSeconds;

            // The server's leave/inactive notification is an outcome; it does
            // not tell observers whether someone quit, crashed, lost Wi-Fi,
            // was kicked, or suppressed position serialization.
            string classification = streamStopped
                ? "state_stream_stopped_before_leave"
                : stateGap.HasValue && stateGap.Value < PreLeaveSilenceSeconds
                    ? "state_seen_near_leave"
                    : "insufficient_state_telemetry";

            _departures.Enqueue(new RemoteDepartureEvidence(
                DateTime.UtcNow, _roomCode,
                otherPlayer.UserId ?? previous?.UserId ?? "",
                otherPlayer.NickName ?? previous?.Name ?? "Player",
                otherPlayer.ActorNumber, otherPlayer.IsInactive,
                previous?.RpcEvents ?? 0, previous?.StateEvents ?? 0,
                previous?.StateStreak ?? 0, rpcGap, stateGap,
                classification, streamStopped));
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
        internal readonly string Classification;
        internal readonly bool StateStreamStoppedBeforeLeave;

        internal RemoteDepartureEvidence(DateTime observedUtc, string roomCode,
            string userId, string playerName, int actorNumber, bool becameInactive,
            int rpcEventsObserved, int stateEventsObserved, int recentStateStreak,
            float? secondsSinceLastRpc, float? secondsSinceLastState,
            string classification, bool stateStreamStoppedBeforeLeave)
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
            StateStreamStoppedBeforeLeave = stateStreamStoppedBeforeLeave;
        }
    }
}
