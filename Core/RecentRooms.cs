using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using GorillaNetworking;
using HarmonyLib;
using System.Reflection;
using System.Threading.Tasks;
using Photon.Pun;

namespace FuckAllCheatersMenu
{
    // Stores only rooms actually visited, not an enumerated list of private rooms.
    // Counts for rooms left behind are snapshots, NOT live occupancy.
    internal sealed class RecentRooms : ILocalModule, IDisposable
    {
        internal sealed class Entry
        {
            internal readonly string Code;
            internal DateTime LastVisitUtc;
            internal int LastKnownPlayers;

            internal Entry(string code, int players, DateTime lastVisitUtc)
            {
                Code = code;
                LastKnownPlayers = players;
                LastVisitUtc = lastVisitUtc;
            }
        }

        private const int MaxEntries = 20;
        private const string PatchId = "com.nexa.facm.strictrecentroomjoin";
        private static RecentRooms? _activeInstance;
        private readonly Harmony _harmony = new Harmony(PatchId);
        private MethodInfo? _createRoomTarget;
        private MethodInfo? _joinFailureTarget;
        private bool _strictJoinActive;
        private bool _creationBlocked;
        private bool _otherJoinFailure;
        private int _notFoundResponses;
        private string _joinTarget = "";
        internal bool QuickJoinAvailable => _createRoomTarget != null &&
            _joinFailureTarget != null;
        private readonly ConfigEntry<string> _historyConfig;
        private readonly List<Entry> _history = new();
        private object? _currentRoom;
        private float _nextPopulationRefresh;
        private ModuleManager? _manager;
        private bool _clearArmed;
        internal int Revision { get; private set; }
        internal IReadOnlyList<Entry> History => _history;

        internal RecentRooms(ConfigFile config)
        {
            _historyConfig = config.Bind("RecentRooms", "Visited",
                "", "Last 20 rooms visited, with last-known population and visit UTC ticks.");
            string raw = _historyConfig.Value;
            foreach (string encoded in raw.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (_history.Count >= MaxEntries)
                {
                    break;
                }

                string[] bits = encoded.Split('|');
                if (bits.Length != 3 || !ValidCode(bits[0]) ||
                    !int.TryParse(bits[1], out int players) ||
                    !long.TryParse(bits[2], out long ticks) ||
                    ticks < DateTime.MinValue.Ticks || ticks > DateTime.MaxValue.Ticks)
                {
                    continue;
                }

                _history.Add(new Entry(bits[0], Math.Max(0, players),
                    new DateTime(ticks, DateTimeKind.Utc)));
            }
            InstallNoCreateGuard();
        }

        private void InstallNoCreateGuard()
        {
            try
            {
                // Game code uses createIfMissing=true on the normal private
                // room flow. Refuse that fallback ONLY for our explicit
                // quick-join operation, to avoid resurrecting empty rooms.
                var type = typeof(NetworkSystemPUN);
                var create = AccessTools.Method(type, "TryCreateRoom",
                    new[] { typeof(string), typeof(RoomConfig) });
                var failure = AccessTools.Method(type, "OnJoinRoomFailed",
                    new[] { typeof(short), typeof(string) });
                if (create == null || failure == null)
                {
                    return;
                }

                _activeInstance = this;
                _harmony.Patch(create, prefix: new HarmonyMethod(
                    AccessTools.Method(typeof(RecentRooms), nameof(BlockCreateForQuickJoin))));
                _harmony.Patch(failure, postfix: new HarmonyMethod(
                    AccessTools.Method(typeof(RecentRooms), nameof(ObserveRoomNotFound))));
                _createRoomTarget = create;
                _joinFailureTarget = failure;
            }
            catch (Exception)
            {
                _activeInstance = null;
                if (_createRoomTarget != null)
                {
                    _harmony.Unpatch(_createRoomTarget, HarmonyPatchType.Prefix, PatchId);
                    _createRoomTarget = null;
                }
                if (_joinFailureTarget != null)
                {
                    _harmony.Unpatch(_joinFailureTarget, HarmonyPatchType.Postfix, PatchId);
                    _joinFailureTarget = null;
                }
            }
        }

        private static bool BlockCreateForQuickJoin(string roomName,
            RoomConfig opts, ref Task<NetJoinResult> __result)
        {
            var instance = _activeInstance;
            if (instance == null || !instance._strictJoinActive ||
                !string.Equals(instance._joinTarget, roomName,
                    StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            instance._creationBlocked = true;
            __result = Task.FromResult(NetJoinResult.Failed_Other);
            return false;
        }

        private static void ObserveRoomNotFound(short __0, string __1)
        {
            var instance = _activeInstance;
            if (instance == null || !instance._strictJoinActive)
            {
                return;
            }

            if (__0 == 32758)
            {
                instance._notFoundResponses++;
            }
            else
            {
                instance._otherJoinFailure = true;
            }
        }

        internal bool QuickJoin(string roomCode)
        {
            if (!QuickJoinAvailable || !ValidCode(roomCode) || _strictJoinActive ||
                PhotonNetworkController.Instance == null ||
                NetworkSystem.Instance == null)
            {
                _manager!.Status = QuickJoinAvailable
                    ? "Room join is already running or unavailable"
                    : "Strict no-create join unavailable on this game build";
                return false;
            }

            if (IsCurrentRoom(roomCode))
            {
                _manager!.Status = "You are already in room " + StreamerPrivacy.RoomCode(roomCode);
                return false;
            }

            _strictJoinActive = true;
            _joinTarget = roomCode;
            _creationBlocked = false;
            _otherJoinFailure = false;
            _notFoundResponses = 0;
            try
            {
                // Use the game's own connection flow and its join callback.
                // Our narrowly scoped guard blocks only the create-room
                // fallback if the target code cannot be joined.
                PhotonNetworkController.Instance.AttemptToJoinSpecificRoomWithCallback(
                    roomCode, JoinType.Solo, result => FinishQuickJoin(roomCode, result));
                _manager!.Status = "Joining existing room " + StreamerPrivacy.RoomCode(roomCode) + "...";
                return true;
            }
            catch (Exception error)
            {
                _strictJoinActive = false;
                _joinTarget = "";
                _manager!.Status = "Room join failed to start: " + error.GetType().Name;
                return false;
            }
        }

        private void FinishQuickJoin(string code, NetJoinResult result)
        {
            // A callback may arrive after another menu action; only
            // resolve the join operation that created this callback.
            if (!_strictJoinActive || _joinTarget != code)
            {
                return;
            }

            bool blocked = _creationBlocked;
            bool other = _otherJoinFailure;
            int notFound = _notFoundResponses;
            _strictJoinActive = false;
            _joinTarget = "";

            if (result == NetJoinResult.Success || result == NetJoinResult.AlreadyInRoom)
            {
                _manager!.Status = "Joined " + StreamerPrivacy.RoomCode(code);
            }
            else if (result == NetJoinResult.Failed_Full)
            {
                _manager!.Status = "Room " + StreamerPrivacy.RoomCode(code) + " is full (kept in history)";
            }
            else
            {
                int regionCount = NetworkSystem.Instance?.regionNames?.Length ?? 0;
                if (blocked && !other && regionCount > 0 && notFound >= regionCount)
                {
                    // Each configured region explicitly replied NotFound;
                    // unlike a missing public listing, this is authoritative
                    // negative evidence. Do not remove on timeout / failure.
                    Remove(code);
                    _manager!.Status = "Room not found in any region; removed " + StreamerPrivacy.RoomCode(code);
                }
                else
                {
                    _manager!.Status = blocked ?
                        "Room wasn't found (or network unavailable); kept in history" :
                        "Join failed; history retained";
                }
            }
        }

        public void Register(ModuleManager manager)
        {
            _manager = manager;
            manager.Register("Rooms", new MenuEntry("Recent Room History", () =>
            {
                manager.Status = _history.Count + " visited rooms saved; open Recent Rooms on HOME";
            }));
            manager.Register("Rooms", new MenuEntry("Arm Clear History", () =>
            {
                _clearArmed = true;
                manager.Status = "Choose Confirm Clear History to remove saved room codes";
            }));
            manager.Register("Rooms", new MenuEntry("Confirm Clear History", () =>
            {
                if (!_clearArmed)
                {
                    manager.Status = "Choose Arm Clear History first";
                    return;
                }

                _clearArmed = false;
                _history.Clear();
                Persist();
                Revision++;
                manager.Status = "Recent room history cleared";
            }));
        }

        public void Tick(float deltaTime)
        {
            var room = PhotonNetwork.CurrentRoom;
            if (room == null)
            {
                if (_currentRoom != null)
                {
                    // Persist the most recent population from the room we
                    // actually left; not a fabricated "live" count.
                    Persist();
                }
                _currentRoom = null;
                return;
            }

            if (!ReferenceEquals(room, _currentRoom))
            {
                _currentRoom = room;
                Remember(room.Name, room.PlayerCount);
            }
            else if (UnityEngine.Time.unscaledTime >= _nextPopulationRefresh)
            {
                _nextPopulationRefresh = UnityEngine.Time.unscaledTime + 2f;
                foreach (Entry item in _history)
                {
                    if (string.Equals(item.Code, room.Name, StringComparison.OrdinalIgnoreCase))
                    {
                        // This is the only room whose player count is currently known.
                        if (item.LastKnownPlayers != room.PlayerCount)
                        {
                            item.LastKnownPlayers = room.PlayerCount;
                            Revision++;
                        }
                        break;
                    }
                }
            }
        }

        internal bool IsCurrentRoom(string code)
        {
            return PhotonNetwork.InRoom &&
                string.Equals(PhotonNetwork.CurrentRoom?.Name, code,
                    StringComparison.OrdinalIgnoreCase);
        }

        internal int? CurrentPlayerCount(string code)
        {
            return IsCurrentRoom(code) ? PhotonNetwork.CurrentRoom?.PlayerCount : null;
        }

        internal void Remember(string code, int count)
        {
            if (!ValidCode(code))
            {
                return;
            }

            RemoveInternal(code);
            _history.Insert(0, new Entry(code, Math.Max(0, count), DateTime.UtcNow));
            if (_history.Count > MaxEntries)
            {
                _history.RemoveAt(_history.Count - 1);
            }

            Persist();
            Revision++;
        }

        internal void Remove(string code)
        {
            if (RemoveInternal(code))
            {
                Persist();
                Revision++;
            }
        }

        private bool RemoveInternal(string code)
        {
            int before = _history.Count;
            _history.RemoveAll(e => string.Equals(e.Code, code,
                StringComparison.OrdinalIgnoreCase));
            return _history.Count != before;
        }

        private static bool ValidCode(string code)
        {
            if (string.IsNullOrEmpty(code) || code.Length > 32)
            {
                return false;
            }

            foreach (char c in code)
            {
                if (!char.IsLetterOrDigit(c) && c != '_' && c != '-')
                {
                    return false;
                }
            }

            return true;
        }

        public void Dispose()
        {
            _strictJoinActive = false;
            _joinTarget = "";
            if (_activeInstance == this)
            {
                _activeInstance = null;
            }

            if (_createRoomTarget != null)
            {
                _harmony.Unpatch(_createRoomTarget, HarmonyPatchType.Prefix, PatchId);
                _createRoomTarget = null;
            }

            if (_joinFailureTarget != null)
            {
                _harmony.Unpatch(_joinFailureTarget, HarmonyPatchType.Postfix, PatchId);
                _joinFailureTarget = null;
            }
        }

        private void Persist()
        {
            var lines = new List<string>();
            foreach (Entry item in _history)
            {
                lines.Add(item.Code + "|" + item.LastKnownPlayers + "|" +
                    item.LastVisitUtc.Ticks);
            }

            _historyConfig.Value = string.Join(";", lines);
        }
    }
}
