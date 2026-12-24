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
            internal readonly VRRig Rig;

            internal SelectedPlayer(string id, string name, string room, int actor,
                int playerCount, float distance, int ping, int fps, VRRig rig)
            {
                Rig = rig;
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
        private GameObject? _endMarker;
        private VRRig? _lockedRig;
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
                _lockedRig = null;
                manager.Status = _mode == TargetMode.Profile
                    ? "Profile Gun: aim + press opposite trigger" : "Profile Gun disabled";
            }, () => ProfileEnabled));
            manager.Register("Player Tools", new MenuEntry("Report Gun (Draft)", () =>
            {
                _mode = _mode == TargetMode.Report ? TargetMode.Off : TargetMode.Report;
                _triggerHeld = true;
                _lockedRig = null;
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
                _lockedRig = null;
                HideBeam();
                return;
            }

            // The beam starts near the index fingertip, but its direction
            // follows the HAND orientation. The animated finger curls when
            // the trigger is pulled and must not rotate the gun's aim.
            if (!TryGetIndexRay(out Vector3 origin, out Vector3 direction))
            {
                _lockedRig = null;
                HideBeam();
                return;
            }

            bool triggerDown;
            try
            {
                triggerDown = ControllerInputPoller.TriggerFloat(
                    _settings.RightHandMenu ? XRNode.LeftHand : XRNode.RightHand) > 0.85f;
            }
            catch (Exception)
            {
                HideBeam();
                return;
            }

            bool newPress = triggerDown && !_triggerHeld;
            _triggerHeld = triggerDown;
            if (!triggerDown)
            {
                _lockedRig = null;
            }

            // Only a fresh trigger edge chooses a player. While held, the
            // local visual endpoint follows that selected rig, not the
            // animated index finger or any new player under the cursor.
            if (newPress)
            {
                SelectedPlayer? player = FindAimTarget(origin, direction);
                if (player == null)
                {
                    _menu!.Status = "Player Gun: no visible player under pointer";
                }
                else
                {
                    _lockedRig = player.Rig;
                    if (_mode == TargetMode.Profile)
                    {
                        OnProfileSelected?.Invoke(player);
                        _menu!.Status = "Selected " +
                            StreamerPrivacy.SafeText(player.Name) + " | " +
                            StreamerPrivacy.UserId(player.UserId);
                    }
                    else
                    {
                        OnReportSelected?.Invoke(player);
                        _menu!.Status = "Review draft: " + player.Name + " | no game report sent";
                    }
                }
            }

            // A held lock needs headset-refresh-rate tracking. Only the
            // idle aiming orb is throttled to 20 Hz; locked tracking reads
            // one cached VRRig transform and performs no physics raycast.
            if ((_lockedRig != null && _triggerHeld) ||
                Time.unscaledTime >= _nextBeamUpdate)
            {
                _nextBeamUpdate = Time.unscaledTime + 0.05f;
                UpdateBeam(origin, direction);
            }
        }

        private bool TryGetIndexRay(out Vector3 origin, out Vector3 direction)
        {
            origin = Vector3.zero;
            direction = Vector3.zero;
            GorillaTagger? tagger = GorillaTagger.Instance;
            if (tagger == null)
            {
                return false;
            }

            bool shootLeft = _settings.RightHandMenu;
            Transform? hand = shootLeft
                ? tagger.leftHandTransform : tagger.rightHandTransform;
            if (hand == null)
            {
                return false;
            }

            // Common Gorilla Tag gun-menu convention: stable controller
            // orientation, independent of the trigger's finger animation.
            direction = hand.forward;
            if (!Finite(direction) || direction.sqrMagnitude < 0.25f)
            {
                return false;
            }
            direction.Normalize();

            // Preserve an index-tip beam origin when the finger bones are
            // available. If they aren't, use the hand's front surface.
            VRRig? localRig = tagger.offlineVRRig;
            Transform? distal = localRig == null ? null :
                shootLeft ? localRig.leftIndex?.fingerBone3 :
                    localRig.rightIndex?.fingerBone3;
            if (distal != null && Finite(distal.position))
            {
                origin = distal.position + direction * 0.018f;
            }
            else
            {
                origin = hand.position + direction * 0.08f;
            }

            return Finite(origin);
        }

        private static bool Finite(Vector3 value)
        {
            return !float.IsNaN(value.x) && !float.IsInfinity(value.x) &&
                !float.IsNaN(value.y) && !float.IsInfinity(value.y) &&
                !float.IsNaN(value.z) && !float.IsInfinity(value.z);
        }

        private void HideBeam()
        {
            if (_beam != null)
            {
                _beam.enabled = false;
            }

            if (_endMarker != null)
            {
                _endMarker.SetActive(false);
            }
        }

        private void UpdateBeam(Vector3 origin, Vector3 direction)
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

                _endMarker = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                _endMarker.name = "FACM Player Gun Endpoint";
                _endMarker.transform.localScale = Vector3.one * 0.05f;
                Collider? collider = _endMarker.GetComponent<Collider>();
                if (collider != null)
                {
                    collider.enabled = false;
                }
                Renderer markerRenderer = _endMarker.GetComponent<Renderer>();
                markerRenderer.sharedMaterial = _beamMaterial;
                markerRenderer.shadowCastingMode =
                    UnityEngine.Rendering.ShadowCastingMode.Off;
                markerRenderer.receiveShadows = false;
            }

            if (_beam == null)
            {
                return;
            }

            Color marker = _mode == TargetMode.Report ?
                new Color32(255, 213, 65, 228) : new Color32(92, 193, 253, 228);
            _beam.startColor = marker;
            _beam.endColor = marker;
            if (_beamMaterial != null)
            {
                _beamMaterial.color = marker;
            }

            Vector3 end;
            if (_lockedRig != null && _triggerHeld &&
                !_lockedRig.isLocal &&
                _lockedRig.gameObject.activeInHierarchy &&
                _lockedRig.headMesh != null)
            {
                // Lock-on follows the target until the trigger is released.
                end = _lockedRig.headMesh.transform.position;
            }
            else
            {
                _lockedRig = null;
                // One environment raycast per 50ms for the aiming orb,
                // avoiding a player-rig scan on every rendered frame.
                Vector3 castStart = origin + direction * 0.10f;
                if (Physics.Raycast(castStart, direction, out RaycastHit hit,
                    MaxAimDistance, Physics.DefaultRaycastLayers,
                    QueryTriggerInteraction.Ignore))
                {
                    end = hit.point;
                }
                else
                {
                    end = origin + direction * MaxAimDistance;
                }
            }

            _beam.enabled = true;
            _beam.SetPosition(0, origin);
            _beam.SetPosition(1, end);
            if (_endMarker != null)
            {
                _endMarker.SetActive(true);
                _endMarker.transform.position = end;
            }
        }

        public void Dispose()
        {
            _lockedRig = null;
            if (_endMarker != null)
            {
                UnityEngine.Object.Destroy(_endMarker);
                _endMarker = null;
            }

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
                    container.PlayerStats.Ping, container.PlayerStats.FPS, rig);
            }

            return selected;
        }
    }
}
