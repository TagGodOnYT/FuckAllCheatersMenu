using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using Photon.Pun;

namespace FuckAllCheatersMenu
{
    // Stores only rooms actually visited, not an enumerated list of private rooms.
    // Counts for rooms left behind are snapshots, NOT live occupancy.
    internal sealed class RecentRooms : ILocalModule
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
