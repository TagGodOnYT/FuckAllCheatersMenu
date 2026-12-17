using System;
using System.Collections.Generic;
using Photon.Pun;
using UnityEngine;

namespace FuckAllCheatersMenu
{
    internal sealed class PlayerNameplates : ILocalModule, IDisposable
    {
        private readonly AntiCheatMonitor _monitor;
        private readonly Dictionary<VRRig, PlayerNameplate> _plates = new();
        private readonly HashSet<VRRig> _seen = new();
        private readonly List<VRRig> _remove = new();
        private Font? _font;
        private PlayerNameplate.Artwork? _artwork;
        private const float MaxDistance = 60f;
        private float _nextReportRefresh;
        public bool Enabled { get; private set; } = true;
        public bool ShowStats { get; private set; } = true;

        public PlayerNameplates(AntiCheatMonitor monitor)
        {
            _monitor = monitor;
        }

        public void Register(ModuleManager manager)
        {
            manager.Register("Player Inspector", new MenuEntry("Player Nameplates", () =>
            {
                Enabled = !Enabled;

                if (!Enabled)
                {
                    Dispose();
                }
            }, () => Enabled));
            manager.Register("Player Inspector", new MenuEntry("Player Stats", () => ShowStats = !ShowStats, () => ShowStats));
        }

        public void Tick(float deltaTime)
        {
            var camera = Camera.main;

            if (!Enabled || !PhotonNetwork.InRoom || camera == null || VRRigCache.Instance == null)
            {
                if (_plates.Count > 0)
                {
                    Dispose();
                }

                return;
            }

            if (_font == null)
            {
                _font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            }

            _seen.Clear();
            bool refreshReports = Time.unscaledTime >= _nextReportRefresh;
            if (refreshReports)
            {
                _nextReportRefresh = Time.unscaledTime + 1f;
            }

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

                var owner = rig.Creator;

                if (owner == null || owner.IsLocal || string.IsNullOrEmpty(owner.UserId))
                {
                    continue;
                }

                Vector3 position = rig.headMesh.transform.position + Vector3.up * 0.32f;
                Vector3 offset = position - camera.transform.position;

                if (!IsFinite(position) || !IsFinite(offset) || offset.sqrMagnitude > MaxDistance * MaxDistance)
                {
                    continue;
                }

                _seen.Add(rig);

                bool refreshPlayerReport = refreshReports;
                if (!_plates.TryGetValue(rig, out var plate))
                {
                    _artwork ??= new PlayerNameplate.Artwork();
                    plate = new PlayerNameplate(_font, _artwork);
                    _plates.Add(rig, plate);
                    refreshPlayerReport = true;
                }

                // World-space UI uses normal scene depth testing. Do not render
                // hidden rigs or use an always-on-top shader.
                string nickname = AntiCheatMonitor.Clean(owner.SanitizedNickName ?? owner.NickName ?? "Player", 32);
                var report = refreshPlayerReport ? _monitor.GetReport(owner.UserId) : null;
                plate.Update(position, camera, nickname, report, refreshPlayerReport, ShowStats, container.PlayerStats, deltaTime);
            }

            _remove.Clear();

            foreach (var pair in _plates)
            {
                if (pair.Key == null || !_seen.Contains(pair.Key))
                {
                    pair.Value.Dispose();
                    _remove.Add(pair.Key);
                }
            }

            foreach (VRRig rig in _remove)
            {
                _plates.Remove(rig);
            }
        }

        private static bool IsFinite(Vector3 value)
        {
            return !float.IsNaN(value.x) && !float.IsInfinity(value.x) &&
                !float.IsNaN(value.y) && !float.IsInfinity(value.y) &&
                !float.IsNaN(value.z) && !float.IsInfinity(value.z);
        }

        public void Dispose()
        {
            foreach (var plate in _plates.Values)
            {
                plate.Dispose();
            }

            _plates.Clear();
            _seen.Clear();
            _remove.Clear();
            _artwork?.Dispose();
            _artwork = null;
            _nextReportRefresh = 0f;
        }
    }
}
