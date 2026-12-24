using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx.Configuration;
using Photon.Pun;
using UnityEngine;

namespace FuckAllCheatersMenu.Modules
{
    // Read-only, cosmetic-based staff/guide hint.
    // Absolutely no persistent player identifiers or nicknames are displayed,
    // logged, or passed to notification code (regardless of Streamer Mode).
    internal sealed class StaffCosmeticObserver : ILocalModule, IDisposable
    {
        private const float ScanIntervalSeconds = 0.8f;

        private readonly ConfigEntry<bool> _alertsEnabled;
        private readonly VrSafetyNotifications _hud;
        private readonly Action<string> _log;
        private readonly Dictionary<int, int> _announcedByActor = new();
        private readonly HashSet<int> _actorsInRoom = new();
        private readonly List<int> _staleActors = new();
        private FieldInfo? _cosmeticsField;
        private FieldInfo? _ownedCosmeticsField;
        private PropertyInfo? _cosmeticsProperty;
        private bool _sourceChecked;
        private float _nextScanAt;
        private object? _room;

        internal StaffCosmeticObserver(ConfigFile config, VrSafetyNotifications hud,
            Action<string> log)
        {
            _hud = hud;
            _log = log;
            _alertsEnabled = config.Bind("Safety", "StaffCosmeticAlerts", true,
                "Show advisory alerts for remote Mod Stick, Administrator Badge, " +
                "and Forest Guide/Twig markers. AA badge alone is ignored. " +
                "Notifications never include user IDs or player names.");
        }

        public void Register(ModuleManager manager)
        {
            manager.Register("Safety", new MenuEntry("Staff Cosmetic Alerts", () =>
            {
                _alertsEnabled.Value = !_alertsEnabled.Value;
                _announcedByActor.Clear();
                manager.Status = _alertsEnabled.Value
                    ? "Staff cosmetic alerts ON (IDs never displayed)"
                    : "Staff cosmetic alerts OFF";
            }, () => _alertsEnabled.Value));
        }

        public void Tick(float deltaTime)
        {
            object? room = PhotonNetwork.CurrentRoom;
            if (!ReferenceEquals(_room, room))
            {
                _room = room;
                _announcedByActor.Clear();
                _nextScanAt = 0f;
            }

            if (!_alertsEnabled.Value || !PhotonNetwork.InRoom || room == null ||
                VRRigCache.Instance == null || Time.unscaledTime < _nextScanAt)
            {
                return;
            }

            _nextScanAt = Time.unscaledTime + ScanIntervalSeconds;
            EnsureCosmeticSource();
            if (_cosmeticsField == null && _cosmeticsProperty == null &&
                _ownedCosmeticsField == null)
            {
                return;
            }

            _actorsInRoom.Clear();
            foreach (Photon.Realtime.Player player in PhotonNetwork.PlayerList)
            {
                if (player != null && !player.IsLocal && player.ActorNumber > 0)
                {
                    _actorsInRoom.Add(player.ActorNumber);
                }
            }

            // Actor numbers can eventually be reused after a leave.
            // Never carry a previous player's alert state to a new player.
            _staleActors.Clear();
            foreach (int actor in _announcedByActor.Keys)
            {
                if (!_actorsInRoom.Contains(actor))
                {
                    _staleActors.Add(actor);
                }
            }

            foreach (int actor in _staleActors)
            {
                _announcedByActor.Remove(actor);
            }

            foreach (RigContainer container in VRRigCache.ActiveRigContainers)
            {
                if (container == null || !container.Initialized)
                {
                    continue;
                }

                VRRig rig = container.Rig;
                if (rig == null || rig.isLocal || !rig.gameObject.activeInHierarchy ||
                    rig.Creator == null || rig.Creator.IsLocal)
                {
                    continue;
                }

                int actorNumber = rig.Creator.ActorNumber;
                if (!_actorsInRoom.Contains(actorNumber))
                {
                    continue;
                }

                int flags;
                try
                {
                    string? cosmeticData = _cosmeticsField != null
                        ? _cosmeticsField.GetValue(rig) as string
                        : _cosmeticsProperty?.GetValue(rig) as string;
                    var owned = _ownedCosmeticsField?.GetValue(rig)
                        as IEnumerable<string>;
                    flags = StaffCosmeticClassifier.Classify(cosmeticData) |
                        StaffCosmeticClassifier.Classify(owned);
                }
                catch (Exception)
                {
                    // A rig may be rebuilding as the player joins or leaves.
                    // Optional cosmetic checks must never interrupt gameplay.
                    continue;
                }
                if (flags == StaffCosmeticClassifier.None)
                {
                    continue;
                }

                _announcedByActor.TryGetValue(actorNumber, out int announced);
                int newFlags = flags & ~announced;
                if (newFlags == 0)
                {
                    continue;
                }

                _announcedByActor[actorNumber] = announced | flags;
                // Screen notification is intentionally anonymous even when
                // Streamer Mode is disabled. Do not reveal the player, actor,
                // ID, room, exact cosmetic or network account in HUD or logs.
                // This observation NEVER creates a case, review, report,
                // or automatic OBS capture.
                if (announced == StaffCosmeticClassifier.None)
                {
                    NotifyAnonymous();
                }
            }
        }

        private void EnsureCosmeticSource()
        {
            if (_sourceChecked)
            {
                return;
            }

            _sourceChecked = true;
            try
            {
                const BindingFlags flags = BindingFlags.Instance |
                    BindingFlags.Public | BindingFlags.NonPublic;
                // Reflect only read-only cosmetic data. Never inspect IDs.
                Type rigType = typeof(VRRig);
                _cosmeticsField = rigType.GetField("concatStringOfCosmeticsAllowed", flags);
                if (_cosmeticsField == null)
                {
                    _cosmeticsProperty = rigType.GetProperty("concatStringOfCosmeticsAllowed", flags);
                }

                _ownedCosmeticsField = rigType.GetField("_playerOwnedCosmetics", flags);
                if (_cosmeticsField == null && _cosmeticsProperty == null &&
                    _ownedCosmeticsField == null)
                {
                    _log("Staff cosmetics: no compatible cosmetic source on this build; " +
                        "anonymous advisory alerts unavailable.");
                }
            }
            catch (Exception error)
            {
                _cosmeticsField = null;
                _cosmeticsProperty = null;
                _ownedCosmeticsField = null;
                _log("Staff cosmetics: unable to inspect cosmetic source (" +
                    error.GetType().Name + "); advisory alerts unavailable.");
            }
        }

        private void NotifyAnonymous()
        {
            // Cosmetic appearance is only an indicator and may be spoofed.
            // No user ID, nickname, actor number, room code, or cosmetic name.
            // This is informational; we do not enqueue any incident review.
            _hud.ShowCritical("Possible staff joined",
                "Staff-associated cosmetic observed (unverified).", false);
            _log("Possible staff-associated cosmetic observed (unverified); " +
                "anonymous notice only; no incident opened.");
        }

        public void Dispose()
        {
            _announcedByActor.Clear();
            _actorsInRoom.Clear();
            _staleActors.Clear();
        }
    }
}
