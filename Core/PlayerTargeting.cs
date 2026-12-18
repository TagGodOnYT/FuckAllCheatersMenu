using System;
using Photon.Pun;
using UnityEngine;
using UnityEngine.XR;

namespace FuckAllCheatersMenu
{
    // Explicit local targeting for profile inspection. This is not a
    // networked gun, RPC, weapon, or automatic reporting feature.
    internal sealed class PlayerTargeting : ILocalModule, IDisposable
    {
        internal sealed class SelectedPlayer
        {
            internal readonly string UserId;
            internal readonly string Name;
            internal readonly string RoomCode;
            internal readonly int ActorNumber;
            internal readonly int PlayerCount;
            internal readonly float DistanceMeters;
            internal readonly int Ping;
            internal readonly int Fps;

            internal SelectedPlayer(string id, string name, string room, int actor,
                int playerCount, float distance, int ping, int fps)
            {
                UserId = id;
                Name = name;
                RoomCode = room;
                ActorNumber = actor;
                PlayerCount = playerCount;
                DistanceMeters = distance;
                Ping = ping;
                Fps = fps;
            }
        }

        private const float MaxAimDistance = 45f;
        private const float AimRadiusAtOneMeter = 0.5f;
        private enum TargetMode
        {
            Off,
            Profile,
            Report
        }

        private TargetMode _mode;
        private bool _triggerHeld;
        private GameObject? _beamObject;
        private LineRenderer? _beam;
        private Material? _beamMaterial;
        private float _nextBeamUpdate;
        private readonly LocalMenuSettings _settings;
        private ModuleManager? _menu;

        internal Action<SelectedPlayer>? OnProfileSelected;
        internal Action<SelectedPlayer>? OnReportSelected;
        internal bool ProfileEnabled => _mode == TargetMode.Profile;
        internal bool ReportEnabled => _mode == TargetMode.Report;

        internal PlayerTargeting(LocalMenuSettings settings)
        {
            _settings = settings;
        }

        public void Register(ModuleManager manager)
        {
            _menu = manager;
            manager.Register("Player Tools", new MenuEntry("Profile Gun", () =>
            {
                _mode = _mode == TargetMode.Profile ? TargetMode.Off : TargetMode.Profile;
                _triggerHeld = true;
                manager.Status = _mode == TargetMode.Profile
                    ? "Profile Gun: aim + press opposite trigger" : "Profile Gun disabled";
            }, () => ProfileEnabled));
            manager.Register("Player Tools", new MenuEntry("Report Gun (Draft)", () =>
            {
                _mode = _mode == TargetMode.Report ? TargetMode.Off : TargetMode.Report;
                _triggerHeld = true;
                manager.Status = _mode == TargetMode.Report
                    ? "Report Gun: creates LOCAL review drafts only"
                    : "Report Gun disabled";
            }, () => ReportEnabled));
        }

        public void Tick(float deltaTime)
        {
            if (_mode == TargetMode.Off || !PhotonNetwork.InRoom)
            {
                _triggerHeld = false;
                if (_beam != null)
                {
                    _beam.enabled = false;
                }
                return;
            }

            // Both guns use the real opposite-hand index finger, not the
            // controller forward vector, which can point somewhere else.
            if (!TryGetIndexRay(out Vector3 fingerTip, out Vector3 fingerDirection))
            {
                if (_beam != null)
                {
                    _beam.enabled = false;
                }
                return;
            }

            if (Time.unscaledTime >= _nextBeamUpdate)
            {
                _nextBeamUpdate = Time.unscaledTime + 0.05f;
                UpdateBeam(fingerTip, fingerDirection);
            }

            bool triggerDown;
            try
            {
                triggerDown = ControllerInputPoller.TriggerFloat(
                    _settings.RightHandMenu ? XRNode.LeftHand : XRNode.RightHand) > 0.85f;
            }
            catch (Exception)
            {
                return;
            }

            bool newPress = triggerDown && !_triggerHeld;
            _triggerHeld = triggerDown;
            if (!newPress)
            {
                return;
            }

            // Resolve fresh finger-tracking coordinates when the trigger is
            // pressed; use the exact same ray shown by the aiming beam.
            if (!TryGetIndexRay(out fingerTip, out fingerDirection))
            {
                return;
            }

            SelectedPlayer? player = FindAimTarget(fingerTip, fingerDirection);
            if (player == null)
            {
                _menu!.Status = "Player Gun: no visible player under pointer";
                return;
            }

            if (_mode == TargetMode.Profile)
            {
                OnProfileSelected?.Invoke(player);
                _menu!.Status = "Selected " + player.Name + " | " + player.UserId;
            }
            else
            {
                OnReportSelected?.Invoke(player);
                _menu!.Status = "Review draft: " + player.Name + " | no game report sent";
            }
        }

        private bool TryGetIndexRay(out Vector3 origin, out Vector3 direction)
        {
            origin = Vector3.zero;
            direction = Vector3.zero;
            VRRig? localRig = GorillaTagger.Instance?.offlineVRRig;
            if (localRig == null)
            {
                return false;
            }

            // A right-hand wrist menu uses the left index finger as the gun.
            // A left-hand wrist menu uses the right index finger.
            Transform? distal = null;
            Transform? middle = null;
            if (_settings.RightHandMenu && localRig.leftIndex != null)
            {
                distal = localRig.leftIndex.fingerBone3;
                middle = localRig.leftIndex.fingerBone2;
            }
            else if (!_settings.RightHandMenu && localRig.rightIndex != null)
            {
                distal = localRig.rightIndex.fingerBone3;
                middle = localRig.rightIndex.fingerBone2;
            }

            if (distal == null || middle == null)
            {
                return false;
            }

            Vector3 segment = distal.position - middle.position;
            if (!Finite(segment) || segment.sqrMagnitude < 0.000001f)
            {
                return false;
            }

            direction = segment.normalized;
            origin = distal.position + direction * 0.012f;
            return Finite(origin);
        }

        private static bool Finite(Vector3 value)
        {
            return !float.IsNaN(value.x) && !float.IsInfinity(value.x) &&
                !float.IsNaN(value.y) && !float.IsInfinity(value.y) &&
                !float.IsNaN(value.z) && !float.IsInfinity(value.z);
        }

        private void UpdateBeam(Vector3 fingerTip, Vector3 fingerDirection)
        {
            if (_beam == null)
            {
                Shader? shader = Shader.Find("Sprites/Default");
                if (shader == null || !shader.isSupported)
                {
                    return;
                }

                _beamObject = new GameObject("FACM Local Player Pointer");
                _beam = _beamObject.AddComponent<LineRenderer>();
                _beamMaterial = new Material(shader);
                _beamMaterial.name = "FACM Player Pointer Material";
                _beam.sharedMaterial = _beamMaterial;
                _beam.positionCount = 2;
                _beam.useWorldSpace = true;
                _beam.startWidth = 0.008f;
                _beam.endWidth = 0.002f;
                _beam.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                _beam.receiveShadows = false;
            }

            if (_beam == null)
            {
                return;
            }

            Color marker = _mode == TargetMode.Report ?
                new Color32(255, 213, 65, 228) : new Color32(92, 193, 253, 228);
            _beam.startColor = marker;
            _beam.endColor = marker;
            _beam.enabled = true;
            _beam.SetPosition(0, fingerTip);
            _beam.SetPosition(1, fingerTip + fingerDirection * MaxAimDistance);
        }

        public void Dispose()
        {
            if (_beamObject != null)
            {
                UnityEngine.Object.Destroy(_beamObject);
                _beamObject = null;
                _beam = null;
            }

            if (_beamMaterial != null)
            {
                UnityEngine.Object.Destroy(_beamMaterial);
                _beamMaterial = null;
            }
        }

        internal static SelectedPlayer? FindAimTarget(Vector3 origin, Vector3 forward)
        {
            if (forward.sqrMagnitude < 0.1f || VRRigCache.Instance == null)
            {
                return null;
            }

            Vector3 dir = forward.normalized;
            float nearest = MaxAimDistance;
            SelectedPlayer? selected = null;

            // Only perform rig scans on an explicit trigger press, not every
            // rendered frame; select the closest plausible head to the ray.
            foreach (RigContainer container in VRRigCache.ActiveRigContainers)
            {
                if (container == null || !container.Initialized)
                {
                    continue;
                }

                VRRig rig = container.Rig;
                if (rig == null || rig.isLocal || !rig.gameObject.activeInHierarchy ||
                    rig.headMesh == null || rig.IsPlayerMeshHidden)
                {
                    continue;
                }

                var player = rig.Creator;
                if (player == null || player.IsLocal || string.IsNullOrEmpty(player.UserId))
                {
                    continue;
                }

                Vector3 head = rig.headMesh.transform.position;
                Vector3 delta = head - origin;
                float along = Vector3.Dot(delta, dir);
                if (along < 0.2f || along > nearest || float.IsNaN(along))
                {
                    continue;
                }

                Vector3 nearestOnRay = origin + dir * along;
                float radius = AimRadiusAtOneMeter + along * 0.02f;
                if ((head - nearestOnRay).sqrMagnitude > radius * radius)
                {
                    continue;
                }

                // If static level geometry blocks the view, don't select a
                // player on the other side of a wall.
                if (Physics.Linecast(origin, head, out RaycastHit hit,
                    Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) &&
                    hit.collider != null &&
                    hit.collider.GetComponentInParent<VRRig>() == null)
                {
                    continue;
                }

                nearest = along;
                selected = new SelectedPlayer(player.UserId,
                    AntiCheatMonitor.Clean(player.SanitizedNickName ?? player.NickName ?? "Player", 32),
                    PhotonNetwork.CurrentRoom?.Name ?? "", player.ActorNumber,
                    PhotonNetwork.CurrentRoom?.PlayerCount ?? 0, along,
                    container.PlayerStats.Ping, container.PlayerStats.FPS);
            }

            return selected;
        }
    }
}
