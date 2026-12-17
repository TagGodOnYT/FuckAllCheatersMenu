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
        private readonly List<Vector3> _headPositions = new();
        private readonly RaycastHit[] _occlusionHits = new RaycastHit[32];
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

            _headPositions.Clear();
            foreach (RigContainer container in VRRigCache.ActiveRigContainers)
            {
                if (container != null && container.Initialized && container.Rig != null &&
                    !container.Rig.isLocal && container.Rig.gameObject.activeInHierarchy &&
                    !container.Rig.IsPlayerMeshHidden && container.Rig.headMesh != null)
                {
                    Vector3 head = container.Rig.headMesh.transform.position;
                    if (IsFinite(head))
                    {
                        _headPositions.Add(head);
                    }
                }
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

                // Move the local plate in front of avatar geometry along its view ray.
                // It remains a normal depth-tested world-space canvas.
                string nickname = AntiCheatMonitor.Clean(owner.SanitizedNickName ?? owner.NickName ?? "Player", 32);
                var report = refreshPlayerReport ? _monitor.GetReport(owner.UserId) : null;
                float depthRatio = GetAvatarClearance(camera, offset);
                plate.Update(position, camera, nickname, report, refreshPlayerReport, ShowStats, container.PlayerStats, deltaTime, depthRatio);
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

        private float GetAvatarClearance(Camera camera, Vector3 offset)
        {
            float distance = offset.magnitude;
            float minimumDistance = Mathf.Max(0.45f, camera.nearClipPlane + 0.12f);
            if (distance <= minimumDistance)
            {
                return 1f;
            }

            Vector3 direction = offset / distance;
            float depth = distance - Mathf.Min(0.65f, distance * 0.4f);

            // Clear intervening heads too, without changing the projected anchor.
            foreach (Vector3 head in _headPositions)
            {
                Vector3 relative = head - camera.transform.position;
                float along = Vector3.Dot(relative, direction);
                if (along <= 0f || along >= distance + 0.6f)
                {
                    continue;
                }

                float side = (relative - direction * along).sqrMagnitude;
                if (side <= 0.65f * 0.65f)
                {
                    depth = Mathf.Min(depth, along - 0.65f);
                }
            }

            depth = Mathf.Clamp(depth, minimumDistance, distance);
            if (depth >= distance - 0.01f)
            {
                return 1f;
            }

            // Do not cross map collision geometry to reach the foreground.
            // Full buffers are ambiguous: retain the original depth in that case.
            int count = Physics.RaycastNonAlloc(camera.transform.position, direction, _occlusionHits,
                distance, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            if (count == _occlusionHits.Length)
            {
                return 1f;
            }

            for (int i = 0; i < count; i++)
            {
                var hit = _occlusionHits[i];
                if (hit.distance < depth || hit.collider == null ||
                    hit.collider.GetComponentInParent<VRRig>() != null)
                {
                    continue;
                }

                depth = Mathf.Max(depth, Mathf.Min(distance, hit.distance + 0.04f));
            }

            return depth / distance;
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
            _headPositions.Clear();
            _artwork?.Dispose();
            _artwork = null;
            _nextReportRefresh = 0f;
        }
    }
}
