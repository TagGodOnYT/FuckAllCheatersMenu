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
            if (_cosmeticsField == null && _cosmeticsProperty == null)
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

                string? cosmeticData;
                try
                {
                    cosmeticData = _cosmeticsField != null
                        ? _cosmeticsField.GetValue(rig) as string
                        : _cosmeticsProperty?.GetValue(rig) as string;
                }
                catch (Exception)
                {
                    // The game can change rig data while a player joins/leaves.
                    // Never let an optional cosmetic check break gameplay.
                    continue;
                }

                int flags = StaffCosmeticClassifier.Classify(cosmeticData);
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
                // Use category only: NOT the name, PlayFab ID, actor number,
                // room code, account identifiers, or full cosmetics payload.
                if ((newFlags & StaffCosmeticClassifier.AdminBadge) != 0)
                {
                    Notify("Administrator Badge", "Staff-associated cosmetic observed; unverified.");
                }
                if ((newFlags & StaffCosmeticClassifier.Stick) != 0)
                {
                    Notify("Mod Stick", "Stick holder observed; staff status unverified.");
                }
                if ((newFlags & StaffCosmeticClassifier.ForestGuide) != 0)
                {
                    Notify("Forest Guide / Twig", "Guide marker observed; not proof of current staff.");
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
            const BindingFlags flags = BindingFlags.Instance |
                BindingFlags.Public | BindingFlags.NonPublic;
            // Reflect to avoid a hard version-specific game-field dependency.
            // Allowed cosmetics are a remote rig claim, NOT verified privileges.
            Type rigType = typeof(VRRig);
            _cosmeticsField = rigType.GetField("concatStringOfCosmeticsAllowed", flags);
            if (_cosmeticsField == null)
            {
                _cosmeticsProperty = rigType.GetProperty("concatStringOfCosmeticsAllowed", flags);
            }

            if (_cosmeticsField == null && _cosmeticsProperty == null)
            {
                _log("Staff cosmetics: remote rig cosmetic source unavailable on this build; " +
                    "advisory alerts disabled until compatible game update.");
            }
        }

        private void Notify(string cosmetic, string detail)
        {
            // Explicitly enabled alert independent of passive Safety notifications.
            _hud.ShowCritical("Staff cosmetic: " + cosmetic, detail, false);
            _log("Staff cosmetic indicator observed: " + cosmetic +
                " (unverified; no identifiers collected in this observer).");
        }

        public void Dispose()
        {
            _announcedByActor.Clear();
            _actorsInRoom.Clear();
            _staleActors.Clear();
        }
    }
}
