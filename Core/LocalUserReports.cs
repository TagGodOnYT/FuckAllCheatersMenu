using System;
using System.Collections.Generic;
using BepInEx.Configuration;

namespace FuckAllCheatersMenu
{
    // User-chosen local labels only. Never alters the game's user inventory,
    // matchmaking, account flags, or anti-cheat reports.
    internal sealed class LocalUserReports : ILocalModule
    {
        private const int MaxUsers = 128;
        private readonly ConfigEntry<string> _ids;
        private readonly HashSet<string> _reported = new(StringComparer.OrdinalIgnoreCase);
        private bool _clearArmed;

        internal LocalUserReports(ConfigFile config)
        {
            _ids = config.Bind("LocalReports", "ReportedUserIds", "",
                "Locally marked user IDs; stored only on this PC. No game backend submission.");
            foreach (string part in _ids.Value.Split(new[] { ',' },
                StringSplitOptions.RemoveEmptyEntries))
            {
                if (_reported.Count >= MaxUsers)
                {
                    break;
                }

                if (ValidId(part))
                {
                    _reported.Add(part);
                }
            }
        }

        internal bool IsReported(string? id)
        {
            return !string.IsNullOrEmpty(id) && _reported.Contains(id);
        }

        internal bool Mark(string id)
        {
            if (!ValidId(id) || (_reported.Count >= MaxUsers && !_reported.Contains(id)))
            {
                return false;
            }

            if (!_reported.Add(id))
            {
                return true;
            }

            // This config write occurs only on an explicit user confirmation.
            _ids.Value = string.Join(",", _reported);
            return true;
        }

        private static bool ValidId(string value)
        {
            if (string.IsNullOrEmpty(value) || value.Length > 96)
            {
                return false;
            }

            foreach (char c in value)
            {
                if (!char.IsLetterOrDigit(c) && c != '_' && c != '-')
                {
                    return false;
                }
            }

            return true;
        }

        public void Register(ModuleManager manager)
        {
            manager.Register("Player Tools", new MenuEntry("Arm Clear Local Tags", () =>
            {
                _clearArmed = true;
                manager.Status = "Press Confirm Clear Tags to erase local marks";
            }));
            manager.Register("Player Tools", new MenuEntry("Confirm Clear Tags", () =>
            {
                if (!_clearArmed)
                {
                    manager.Status = "Use Arm Clear Local Tags first";
                    return;
                }

                _clearArmed = false;
                _reported.Clear();
                _ids.Value = "";
                manager.Status = "Local user-report markers cleared";
            }));
        }

        public void Tick(float deltaTime)
        {
        }
    }
}
