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
        private readonly Dictionary<VRRig, FlaggedPlayerOutline?> _outlines = new();
        private readonly Dictionary<VRRig, VisibilitySample> _visibility = new();
        private readonly HashSet<VRRig> _seen = new();
        private readonly List<VRRig> _remove = new();
        private readonly RaycastHit[] _occlusionHits = new RaycastHit[64];
        private Font? _font;
        private PlayerNameplate.Artwork? _artwork;
        private FlaggedPlayerOutline.Materials? _outlineMaterials;
        private bool _outlineShaderChecked;
        private const float MaxDistance = 60f;
        private const float VisibilityInterval = 0.1f;

        private sealed class VisibilitySample
        {
            internal bool Visible;
            internal float NextSampleAt;
        }
        private float _nextReportRefresh;
        public bool Enabled { get; private set; } = true;
        public bool ShowStats { get; private set; } = true;
        public bool ShowOutlines { get; private set; } = true;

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
                    ClearPlates();
                }
                _nextReportRefresh = 0f;
            }, () => Enabled));
            manager.Register("Player Inspector", new MenuEntry("Player Stats", () => ShowStats = !ShowStats, () => ShowStats));
            manager.Register("Player Inspector", new MenuEntry("AC Red Outline", () =>
            {
                ShowOutlines = !ShowOutlines;
                if (!ShowOutlines)
                {
                    ClearOutlines();
                }
                _nextReportRefresh = 0f;
            }, () => ShowOutlines));
        }

        public void Tick(float deltaTime)
        {
            var camera = Camera.main;

            if ((!Enabled && !ShowOutlines) || !PhotonNetwork.InRoom || camera == null || VRRigCache.Instance == null)
            {
                if (_plates.Count > 0 || _outlines.Count > 0)
                {
                    Dispose();
                }

                return;
            }

            if (Enabled && _font == null)
            {
                _font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            }

            _seen.Clear();
            bool refreshReports = Time.unscaledTime >= _nextReportRefresh;
            if (refreshReports)
            {
                _nextReportRefresh = Time.unscaledTime + 1f;
            }

            if (!ShowOutlines || !_monitor.ShowReports)
            {
                ClearOutlines();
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
                PlayerNameplate? plate = null;
                if (Enabled && _font != null)
                {
                    if (!_plates.TryGetValue(rig, out plate))
                    {
                        _artwork ??= new PlayerNameplate.Artwork();
                        plate = new PlayerNameplate(_font, _artwork);
                        _plates.Add(rig, plate);
                        refreshPlayerReport = true;
                    }
                }

                var report = refreshPlayerReport ? _monitor.GetReport(owner.UserId) : null;
                if (plate != null)
                {
                    string nickname = AntiCheatMonitor.Clean(owner.SanitizedNickName ?? owner.NickName ?? "Player", 32);
                    // Cache physics visibility for a short window instead of
                    // performing two raycasts per rig on EVERY render frame.
                    if (!_visibility.TryGetValue(rig, out VisibilitySample? sample))
                    {
                        sample = new VisibilitySample();
                        _visibility.Add(rig, sample);
                    }

                    if (Time.unscaledTime >= sample.NextSampleAt)
                    {
                        sample.Visible = HasMapLineOfSight(camera.transform.position, offset) &&
                            HasMapLineOfSight(camera.transform.position, offset - Vector3.up * 0.32f);
                        // Stagger checks across rigs to avoid synchronized bursts.
                        sample.NextSampleAt = Time.unscaledTime + VisibilityInterval +
                            ((rig.GetInstanceID() & 7) * 0.007f);
                    }

                    plate.Update(position, camera, nickname, report, refreshPlayerReport, ShowStats, container.PlayerStats, deltaTime, sample.Visible);
                }

                if (ShowOutlines && _monitor.ShowReports)
                {
                    if (refreshPlayerReport)
                    {
                        if (report != null)
                        {
                            if (!_outlines.ContainsKey(rig))
                            {
                                if (!_outlineShaderChecked)
                                {
                                    _outlineShaderChecked = true;
                                    _outlineMaterials = FlaggedPlayerOutline.CreateMaterials();
                                }

                                _outlines.Add(rig, _outlineMaterials != null
                                    ? FlaggedPlayerOutline.TryCreate(rig, _outlineMaterials) : null);
                            }
                        }
                        else if (_outlines.TryGetValue(rig, out var oldOutline))
                        {
                            oldOutline?.Dispose();
                            _outlines.Remove(rig);
                        }
                    }

                    if (_outlines.TryGetValue(rig, out var outline) && outline != null)
                    {
                        outline.Tick(camera);
                    }
                }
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
                _visibility.Remove(rig);
            }

            _remove.Clear();
            foreach (var pair in _outlines)
            {
                if (pair.Key == null || !_seen.Contains(pair.Key))
                {
                    pair.Value?.Dispose();
                    _remove.Add(pair.Key);
                }
            }

            foreach (VRRig rig in _remove)
            {
                _outlines.Remove(rig);
            }
        }

        // Only map collision geometry occludes the plate. Avatar meshes and their
        // cosmetics are ignored; the actual plate never moves toward the camera.
        private bool HasMapLineOfSight(Vector3 origin, Vector3 offset)
        {
            float distance = offset.magnitude;
            if (distance <= 0.01f)
            {
                return true;
            }

            int count = Physics.RaycastNonAlloc(origin, offset / distance, _occlusionHits,
                distance, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            if (count == _occlusionHits.Length)
            {
                return false;
            }

            for (int i = 0; i < count; i++)
            {
                var collider = _occlusionHits[i].collider;
                if (collider != null && collider.GetComponentInParent<VRRig>() == null)
                {
                    return false;
                }
            }

            return true;
        }

        private static bool IsFinite(Vector3 value)
        {
            return !float.IsNaN(value.x) && !float.IsInfinity(value.x) &&
                !float.IsNaN(value.y) && !float.IsInfinity(value.y) &&
                !float.IsNaN(value.z) && !float.IsInfinity(value.z);
        }

        private void ClearPlates()
        {
            foreach (var plate in _plates.Values)
            {
                plate.Dispose();
            }

            _plates.Clear();
            _visibility.Clear();
            _artwork?.Dispose();
            _artwork = null;
        }

        private void ClearOutlines()
        {
            foreach (var outline in _outlines.Values)
            {
                outline?.Dispose();
            }

            _outlines.Clear();

            if (_outlineMaterials != null)
            {
                _outlineMaterials.Dispose();
                _outlineMaterials = null;
            }

            _outlineShaderChecked = false;
        }

        public void Dispose()
        {
            ClearPlates();
            ClearOutlines();
            _seen.Clear();
            _remove.Clear();
            _nextReportRefresh = 0f;
        }
    }
}
